namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal static partial class MySqlGraphEdgeWriter
{
    internal static GraphSupport InspectBulk<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation>(
        GraphBulkRequest<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation> request,
        bool references
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
        where TCorrelation : notnull
    {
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

        if (references
            && request
                .Binding
                .Context
                .GetService<IRelationalTypeMappingSource>()
                .FindMapping(typeof(TCorrelation)) is null)
        {
            return new GraphSupport(
                GraphSupportStatus.Unsupported,
                [new GraphSupportRequirement("MappedNativeCorrelationRequired")]);
        }

        if (references && request.Named)
        {
            return new GraphSupport(
                GraphSupportStatus.Unsupported,
                [new GraphSupportRequirement("IndependentGeneratedCorrelationRequired")]);
        }

        return new GraphSupport(
            GraphSupportStatus.Conditional,
            [
                new GraphSupportRequirement("FiniteTypedInputRequired"),
                new GraphSupportRequirement("QualifiedTypedInputWorkspaceRequired"),
            ]);
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    internal static Task<GraphAddBatchReceipt> BulkAsync<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation>(
        GraphBulkRequest<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation> request,
        Func<GraphEffectSet<GraphCreatedEdge<TGraphKey, TNodeKey, TEdgeKey, TCorrelation>>,
            CancellationToken, Task>? consume,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
        where TCorrelation : notnull => MySqlGraphMutationGroup.RunCompositeAsync(
        request.Binding,
        async callbackCancellationToken =>
        {
            var owner = new BulkStageUnit<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation>(
                request,
                consume is not null,
                callbackCancellationToken);

            var stage = await MySqlGraphMutationBoundaryRunner
                .RunAsync(owner, callbackCancellationToken)
                .ConfigureAwait(false);

            var binding = request.Binding.WithoutVersion();
            var added = 0L;
            var existing = 0L;
            IQueryable<GraphBulkCorrelationRow<TCorrelation>>? correlations = null;

            if (consume is not null)
            {
                // WHY: Publish the real native input ordinals before applying inputs. Flushing
                // a direct buffer afterwards would change ordinals under nonunit AUTO_INCREMENT.
                correlations = await stage
                    .CorrelationsAsync(callbackCancellationToken)
                    .ConfigureAwait(false);
            }

            if (await owner
                    .NamedBatchAsync(callbackCancellationToken)
                    .ConfigureAwait(false) is { } named)
            {
                for (var ordinal = 0L; ordinal < stage.Count; ordinal++)
                {
                    var captured = await stage
                        .ReadAsync(ordinal, callbackCancellationToken)
                        .ConfigureAwait(false);

                    var input = stage.Layout.Restore(captured.Values, default!);

                    if (named.Append(input.Key.Value, input.Structure))
                    {
                        await named
                            .FlushAsync(callbackCancellationToken)
                            .ConfigureAwait(false);
                    }
                }

                await named
                    .FlushAsync(callbackCancellationToken)
                    .ConfigureAwait(false);

                added = named.Added;
                existing = named.Present;
            }
            else if (CanBundle(request))
            {
                added = await CreateBatchesAsync(stage, request, consume is not null, callbackCancellationToken)
                    .ConfigureAwait(false);
            }
            else
            {
                for (var ordinal = 0L; ordinal < stage.Count; ordinal++)
                {
                    var captured = await stage
                        .ReadAsync(ordinal, callbackCancellationToken)
                        .ConfigureAwait(false);

                    var row = stage.Layout.Restore(captured.Values, default!);
                    var input = stage.Layout.Input(captured.Values);
                    EdgeReference<TGraphKey, TNodeKey, TEdgeKey> reference;

                    if (request.Named)
                    {
                        var receipt = await MySqlGraphMutationBoundaryRunner
                            .RunAsync(
                                new AddUnit<TGraphKey, TNodeKey, TEdgeKey>(
                                    new GraphEdgeAddRequest<TGraphKey, TNodeKey, TEdgeKey>(
                                        binding,
                                        row.Key.Value,
                                        row.Structure,
                                        default),
                                    input,
                                    callbackCancellationToken),
                                callbackCancellationToken)
                            .ConfigureAwait(false);

                        reference = receipt.Edge;

                        if (receipt.Outcome is GraphAddOutcome.Added)
                        {
                            added++;
                        }
                        else
                        {
                            existing++;
                        }
                    }
                    else
                    {
                        reference = await CreateAsync(
                                new GraphEdgeCreateRequest<TGraphKey, TNodeKey, TEdgeKey>(
                                    binding,
                                    row.Structure),
                                input,
                                callbackCancellationToken)
                            .ConfigureAwait(false);

                        added++;
                    }

                    if (consume is not null)
                    {
                        await stage
                            .Outputs
                            .RecordAsync(
                                new GraphDirectEdgeChange<TGraphKey, TNodeKey, TEdgeKey>(
                                    captured.Ordinal,
                                    GraphDirectEdgeChangeKind.Added,
                                    reference),
                                callbackCancellationToken)
                            .ConfigureAwait(false);
                    }
                }
            }

            if (consume is not null)
            {
                var created = await stage
                    .Outputs
                    .PublishRelationAsync(callbackCancellationToken)
                    .ConfigureAwait(false);

                var relation = Correlated(created, correlations!);

                var active = true;
                var group = MySqlGraphMutationGroup.Find(request.Binding.HostBinding)
                    ?? throw new InvalidOperationException("Generated output requires its actual mutation owner.");

                var effects = new GraphEffectSet<GraphCreatedEdge<TGraphKey, TNodeKey, TEdgeKey, TCorrelation>>(
                    relation,
                    innerCancellationToken =>
                    {
                        // WHY: The callback shares the flag revoked in finally; a snapshot would
                        // incorrectly permit deferred effects after the callback's ownership ends.
                        // ReSharper disable once AccessToModifiedClosure
                        ObjectDisposedException.ThrowIf(!active, stage);
                        stage.Frame.Validate(innerCancellationToken);
                    },
                    group.EffectLifetime);

                try
                {
                    await MySqlGraphMutationGroup
                        .HandAsync(
                            request.Binding.HostBinding,
                            innerCancellationToken => consume(effects, innerCancellationToken),
                            callbackCancellationToken)
                        .ConfigureAwait(false);
                }
                finally
                {
                    active = false;
                }
            }

            return new GraphAddBatchReceipt(added, existing);
        },
        cancellationToken);

    private static bool CanBundle<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation>(
        GraphBulkRequest<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation> request
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
        where TCorrelation : notnull => !request.Named
        && request.Binding.Options.Algorithms?.MutationComparison?.GeneratedCapture
            is GraphGeneratedCaptureStrategy.BundledReadback
        && GraphGeneratedBatchQualification.IsLocal(
            request.Binding.HostBinding,
            request.Binding.VersionPreconditions.Count)
        && MySqlGraphMutationGroup.Find(request.Binding.HostBinding)
            ?.CaptureDirect is not true;

    private static GraphQueryRelation<GraphCreatedEdge<TGraphKey, TNodeKey, TEdgeKey, TCorrelation>>
        Correlated<TGraphKey, TNodeKey, TEdgeKey, TCorrelation>(
            GraphQueryRelation<GraphDirectEdgeChange<TGraphKey, TNodeKey, TEdgeKey>> created,
            IQueryable<GraphBulkCorrelationRow<TCorrelation>> correlations
        )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
        where TCorrelation : notnull => created.Join(
        correlations,
        change => change.OperationIndex,
        input => input.Ordinal,
        (change, input) => new GraphCreatedEdge<TGraphKey, TNodeKey, TEdgeKey, TCorrelation>(
            input.Value,
            change.Edge));

    /// <summary>Feeds bounded complete input groups to genuine native generated-original readback.</summary>
    private static async ValueTask<long> CreateBatchesAsync<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation>(
        MySqlGraphBulkInputStage<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation> stage,
        GraphBulkRequest<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation> request,
        bool references,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
        where TCorrelation : notnull
    {
        var binding = request.Binding.WithoutVersion();
        long added = 0;

        while (added < stage.Count)
        {
            var size = (int)Math.Min(16, stage.Count - added);

            // WHY: A native stage returns newly allocated scalar snapshots; direct capture lends
            // already owned arrays. Reserve the complete bounded batch before any native allocation,
            // counting borrowed aliases only as row/array administration, never as another cell copy.
            IReadOnlyList<(long Ordinal, EdgeReference<TGraphKey, TNodeKey, TEdgeKey> Edge)> outputs;

            using (var capture = new GraphMutationInputBatch(
                stage.Execution,
                size,
                stage.Layout.Count,
                borrowed: !stage.ReadsNativeSnapshots))
            {
                await capture
                    .CaptureAsync(

                        // WHY: CaptureAsync awaits every callback before the outer batch count advances.
                        // ReSharper disable once AccessToModifiedClosure
                        (index, operationCancellationToken) =>
                            stage.ReadAsync(added + index, operationCancellationToken),
                        cancellationToken)
                    .ConfigureAwait(false);

                outputs = await MySqlGraphMutationBoundaryRunner
                    .RunAsync(
                        new CreateBatchUnit<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation>(
                            binding,
                            capture.Rows,
                            stage.Layout,
                            cancellationToken),
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            if (outputs.Count != size)
            {
                throw Invalid("A complete generated batch returned fewer actual originals than its input.");
            }

            if (references)
            {
                // WHY: CreateBatchesAsync walks outputs in stored order, completing each native operation before
                // advancing.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var index = 0; index < outputs.Count; index++)
                {
                    var output = outputs[index];
                    await stage
                        .Outputs
                        .RecordAsync(
                            new GraphDirectEdgeChange<TGraphKey, TNodeKey, TEdgeKey>(
                                output.Ordinal,
                                GraphDirectEdgeChangeKind.Added,
                                output.Edge),
                            cancellationToken)
                        .ConfigureAwait(false);
                }
            }

            added = checked(added + size);
        }

        return added;
    }
}
