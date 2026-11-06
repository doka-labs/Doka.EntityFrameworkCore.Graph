namespace Doka.EntityFrameworkCore.Graph;

internal abstract partial class GraphRelationalMutationExecutor
{
    protected override GraphSupport InspectBulkCore<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation>(
        GraphBulkRequest<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation> request,
        bool references
    )
    {
        var sources = (request.Source is null
                ? 0
                : 1)
            + (request.AsyncSource is null
                ? 0
                : 1)
            + (request.Query is null
                ? 0
                : 1);

        if (sources != 1)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.InvalidRequest,
                "A bulk mutation requires exactly one finite input source.");
        }

        if (request.Source is IQueryable
            || request.AsyncSource is IQueryable)
        {
            return new GraphSupport(
                GraphSupportStatus.Unsupported,
                [new GraphSupportRequirement("ExplicitProjectedInputRouteRequired")]);
        }

        if (request.Query is { } query
            && !ReferenceEquals(
                query.Provider,
                request.Binding.Context.GetService<IAsyncQueryProvider>()))
        {
            return new GraphSupport(
                GraphSupportStatus.Unsupported,
                [new GraphSupportRequirement("BoundHostProjectedInputRequired")]);
        }

        if (references && request.Named)
        {
            return new GraphSupport(
                GraphSupportStatus.Unsupported,
                [new GraphSupportRequirement("IndependentGeneratedCorrelationRequired")]);
        }

        if (references && !GraphMutationCorrelationMapping.Supports(request.Binding.Context, typeof(TCorrelation)))
        {
            return new GraphSupport(
                GraphSupportStatus.Unsupported,
                [new GraphSupportRequirement("ExactNativeCorrelationDomainRequired")]);
        }

        // WHY: Layout qualification compiles declared expressions without invoking input getters.
        _ = new GraphMutationInputLayout<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation>(
            request,
            references);

        return new GraphSupport(
            GraphSupportStatus.Conditional,
            [
                new GraphSupportRequirement("FiniteTypedInputRequired"),
                new GraphSupportRequirement("QualifiedTypedInputWorkspaceRequired"),
            ]);
    }

    protected override Task<GraphAddBatchReceipt>
        ExecuteBulkCoreAsync<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation>(
            GraphBulkRequest<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation> request,
            Func<GraphEffectSet<GraphCreatedEdge<TGraphKey, TNodeKey, TEdgeKey, TCorrelation>>, CancellationToken, Task>
                ?
                consume,
            CancellationToken cancellationToken
        ) => RunAsync(
        request.Binding,
        async (store, token) =>
        {
            var layout = new GraphMutationInputLayout<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation>(
                request,
                consume is not null);

            await store
                .PrepareDatabaseBeforeImagesAsync(token)
                .ConfigureAwait(false);

            var stage = await OwnAsync(
                    await store
                        .CreateInputStageAsync(layout.Fields, token)
                        .ConfigureAwait(false))
                .ConfigureAwait(false);

            if (request.Binding.Options.Algorithms?.MutationComparison?.InputCapture
                is GraphInputCaptureStrategy.DatabaseStaging)
            {
                // WHY: The reference must really use native input storage; merely choosing the
                // existing lazy stage owner would still execute its small-input direct candidate.
                await stage
                    .ForceDatabaseAsync(token, seal: false)
                    .ConfigureAwait(false);
            }

            await FillAsync(store, stage, layout, request, token)
                .ConfigureAwait(false);

            GraphRelationalEffectRelation<TGraphKey, TNodeKey, TEdgeKey>? outputs = null;
            IQueryable<GraphBulkCorrelationRow<TCorrelation>>? correlations = null;

            if (consume is not null)
            {
                // WHY: Native generated ordinals can have gaps. Publish the input relation before
                // application so every output records the actual staged ordinal, including small inputs.
                correlations = await stage
                    .CorrelationsAsync<TCorrelation>(layout.CorrelationOrdinal, token)
                    .ConfigureAwait(false);

                outputs = await OwnAsync(
                        await GraphRelationalEffectRelation<TGraphKey, TNodeKey, TEdgeKey>
                            .OpenAsync(request.Binding, store.ReadSession, store.ReadPlatform, token)
                            .ConfigureAwait(false))
                    .ConfigureAwait(false);
            }

            long added = 0;
            long present = 0;
            await store
                .PrepareDatabaseBeforeImagesAsync(token)
                .ConfigureAwait(false);

            if (!request.Named
                && CanBundleGenerated(request.Binding, store))
            {
                added = await CreateBundledAsync(store, stage, layout, request, outputs, token)
                    .ConfigureAwait(false);
            }
            else
            {
                await foreach (var row in stage
                    .ReadAsync(token)
                    .ConfigureAwait(false))
                {
                    store.Execution.Checkpoint(token);
                    var normalized = layout.Restore(row.Values, default!);
                    var input = layout.Input(row.Values);
                    GraphEdgeAddReceipt<TGraphKey, TNodeKey, TEdgeKey> result;

                    if (request.Named)
                    {
                        result = await EnsureAsync(
                                store,
                                new GraphEdgeAddRequest<TGraphKey, TNodeKey, TEdgeKey>(
                                    request.Binding,
                                    normalized.Key.Value,
                                    normalized.Structure,
                                    default),
                                input,
                                token)
                            .ConfigureAwait(false);
                    }
                    else
                    {
                        result = new GraphEdgeAddReceipt<TGraphKey, TNodeKey, TEdgeKey>(
                            GraphAddOutcome.Added,
                            await CreateAsync(
                                    store,
                                    new GraphEdgeCreateRequest<TGraphKey, TNodeKey, TEdgeKey>(
                                        request.Binding,
                                        normalized.Structure),
                                    input,
                                    token)
                                .ConfigureAwait(false));
                    }

                    if (result.Outcome is GraphAddOutcome.Added)
                    {
                        added = checked(added + 1);
                    }
                    else
                    {
                        present = checked(present + 1);
                    }

                    if (outputs is not null)
                    {
                        await outputs
                            .RecordDirectAsync(
                                new GraphDirectEdgeChange<TGraphKey, TNodeKey, TEdgeKey>(
                                    row.Ordinal,
                                    GraphDirectEdgeChangeKind.Added,
                                    result.Edge),
                                token)
                            .ConfigureAwait(false);
                    }
                }
            }

            if (consume is not null
                && outputs is not null)
            {
                var relation = await outputs
                    .PublishDirectRelationAsync(token)
                    .ConfigureAwait(false);

                var correlated = relation.Join(
                    correlations
                    ?? throw GraphRelationalMutationRows.Invariant("The staged correlation relation disappeared."),
                    change => change.OperationIndex,
                    input => input.Ordinal,
                    (change, input) => new GraphCreatedEdge<TGraphKey, TNodeKey, TEdgeKey, TCorrelation>(
                        input.Value,
                        change.Edge));

                var frame = _active ?? throw GraphRelationalMutationRows.Invariant("The bulk owner disappeared.");
                var lifetime = frame.EffectLifetime ??= new GraphEffectLifetime();
                frame.Handing = true;

                try
                {
                    await consume(
                            new GraphEffectSet<GraphCreatedEdge<TGraphKey, TNodeKey, TEdgeKey, TCorrelation>>(
                                correlated,
                                current => ValidateEffects(frame, current),
                                lifetime),
                            token)
                        .ConfigureAwait(false);
                }
                finally
                {
                    frame.Handing = false;
                }
            }

            return new GraphAddBatchReceipt(added, present);
        },
        cancellationToken);

    private static async ValueTask FillAsync<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation>(
        GraphRelationalMutationStore store,
        GraphRelationalMutationInputStage stage,
        GraphMutationInputLayout<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation> layout,
        GraphBulkRequest<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation> request,
        CancellationToken token
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
        where TCorrelation : notnull
    {
        if (request.Query is { } query)
        {
            _ = await stage
                .FillQueryAsync(layout.Project(query, preserveNativeOrdinals: true), token)
                .ConfigureAwait(false);

            return;
        }

        Exception? primary = null;
        IEnumerator<TInput>? synchronous = null;
        IAsyncEnumerator<TInput>? asynchronous = null;

        try
        {
            if (request.Source is { } source)
            {
                synchronous = source.GetEnumerator();

                while (synchronous.MoveNext())
                {
                    await AppendAsync(synchronous.Current, token)
                        .ConfigureAwait(false);
                }
            }
            else if (request.AsyncSource is { } asyncSource)
            {
                asynchronous = asyncSource.GetAsyncEnumerator(token);

                while (await asynchronous
                    .MoveNextAsync()
                    .ConfigureAwait(false))
                {
                    await AppendAsync(asynchronous.Current, token)
                        .ConfigureAwait(false);
                }
            }
            else
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.InvalidRequest,
                    "A bulk mutation has no finite input source.");
            }
        }
        catch (Exception failure)
        {
            primary = failure;
        }

        try
        {
            synchronous?.Dispose();
        }
        catch (Exception cleanup)
        {
            Capture(cleanup);
        }

        if (asynchronous is not null)
        {
            try
            {
                await asynchronous
                    .DisposeAsync()
                    .ConfigureAwait(false);
            }
            catch (Exception cleanup)
            {
                Capture(cleanup);
            }
        }

        GraphReadCleanup.Throw(primary);

        return;

        async ValueTask AppendAsync(
            TInput input,
            CancellationToken operationToken
        )
        {
            store.Execution.Checkpoint(operationToken);
            store.Execution.AcquireTransition();
            var values = layout.Read(input, store.Execution);
            store.Execution.Retain(values.Length);

            try
            {
                await stage
                    .AppendAsync(values, operationToken)
                    .ConfigureAwait(false);
            }
            finally
            {
                store.Execution.Release(values.Length);
                Array.Clear(values);
            }
        }

        void Capture(
            Exception cleanup
        )
        {
            if (primary is null)
            {
                primary = cleanup;
            }
            else
            {
                store.Boundary.RecordCleanup(cleanup);
            }
        }
    }

    private static void ValidateEffects(
        Frame frame,
        CancellationToken token
    )
    {
        ObjectDisposedException.ThrowIf(!frame.Handing || frame.Closed, frame);

        frame.Store.Execution.Checkpoint(token);
        frame.Store.ReadSession.Validate(frame.Store.Execution, token);
    }
}
