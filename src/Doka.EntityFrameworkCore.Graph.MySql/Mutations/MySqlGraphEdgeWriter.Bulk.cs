namespace Doka.EntityFrameworkCore.Graph.MySql;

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

    internal static Task<GraphAddBatchReceipt> BulkAsync<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation>(
        GraphBulkRequest<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation> request,
        Func<GraphEffectSet<GraphCreatedEdge<TGraphKey, TNodeKey, TEdgeKey, TCorrelation>>,
            CancellationToken, Task>? consume,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
        where TCorrelation : notnull =>
        MySqlGraphMutationGroup.RunCompositeAsync(
            request.Binding,
            async token =>
            {
                var stage = await MySqlGraphMutationBoundaryRunner
                    .RunAsync(
                        new BulkStageUnit<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation>(
                            request,
                            consume is not null,
                            token),
                        token)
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
                        .CorrelationsAsync(token)
                        .ConfigureAwait(false);
                }

                var bundled = !request.Named
                    && request.Binding.Options.Algorithms?.MutationComparison?.GeneratedCapture
                        is GraphGeneratedCaptureStrategy.BundledReadback
                    && GraphGeneratedBatchQualification.IsLocal(
                        request.Binding.HostBinding,
                        request.Binding.VersionPreconditions.Count)
                    && MySqlGraphMutationGroup.Find(request.Binding.HostBinding)
                        ?.CaptureDirect is not true;

                if (bundled)
                {
                    added = await CreateBatchesAsync(stage, request, consume is not null, token)
                        .ConfigureAwait(false);
                }
                else
                {
                    for (var ordinal = 0L; ordinal < stage.Count; ordinal++)
                    {
                        var captured = await stage
                            .ReadAsync(ordinal, token)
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
                                        token),
                                    token)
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
                                    token)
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
                                    token)
                                .ConfigureAwait(false);
                        }
                    }
                }

                if (consume is not null)
                {
                    var created = await stage
                        .Outputs
                        .PublishRelationAsync(token)
                        .ConfigureAwait(false);

                    var relation = created.Join(
                        correlations!,
                        change => change.OperationIndex,
                        input => input.Ordinal,
                        (change, input) => new GraphCreatedEdge<TGraphKey, TNodeKey, TEdgeKey, TCorrelation>(
                            input.Value,
                            change.Edge));

                    var active = true;
                    var group = MySqlGraphMutationGroup.Find(request.Binding.HostBinding)
                        ?? throw new InvalidOperationException("Generated output requires its actual mutation owner.");

                    var effects = new GraphEffectSet<GraphCreatedEdge<TGraphKey, TNodeKey, TEdgeKey, TCorrelation>>(
                        relation,
                        cancellation =>
                        {
                            ObjectDisposedException.ThrowIf(!active, stage);
                            stage.Frame.Validate(cancellation);
                        },
                        group.EffectLifetime);

                    try
                    {
                        await MySqlGraphMutationGroup
                            .HandAsync(
                                request.Binding.HostBinding,
                                cancellation => consume(effects, cancellation),
                                token)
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

    /// <summary>Feeds bounded complete input groups to genuine native generated-original readback.</summary>
    private static async ValueTask<long> CreateBatchesAsync<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation>(
        MySqlGraphBulkInputStage<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation> stage,
        GraphBulkRequest<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation> request,
        bool references,
        CancellationToken token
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
                    .CaptureAsync((index, operationToken) => stage.ReadAsync(added + index, operationToken), token)
                    .ConfigureAwait(false);

                outputs = await MySqlGraphMutationBoundaryRunner
                    .RunAsync(
                        new CreateBatchUnit<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation>(
                            binding,
                            capture.Rows,
                            stage.Layout,
                            token),
                        token)
                    .ConfigureAwait(false);
            }

            if (outputs.Count != size)
            {
                throw Invalid("A complete generated batch returned fewer actual originals than its input.");
            }

            if (references)
            {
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
                            token)
                        .ConfigureAwait(false);
                }
            }

            added = checked(added + size);
        }

        return added;
    }

    private sealed class BulkStageUnit<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation>
        : Unit<TGraphKey, MySqlGraphBulkInputStage<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation>>
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
        where TCorrelation : notnull
    {
        private readonly bool _references;
        private readonly GraphBulkRequest<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation> _request;
        private MySqlGraphWriteProtection.MaintenanceScope? _inspection;
        private MySqlGraphBulkInputStage<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation>? _stage;

        internal BulkStageUnit(
            GraphBulkRequest<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation> request,
            bool references,
            CancellationToken cancellationToken
        ) : base(request.Binding, cancellationToken)
        {
            _request = request;
            _references = references;
        }

        public override async ValueTask<MySqlGraphBulkInputStage<TGraphKey, TNodeKey, TEdgeKey, TInput, TData,
            TCorrelation>> ExecuteAsync(
            MySqlGraphMutationScope scope,
            CancellationToken cancellationToken
        )
        {
            await ReadRuntimeAsync(scope, cancellationToken)
                .ConfigureAwait(false);

            await ProtectSourceClosureAsync(scope, cancellationToken)
                .ConfigureAwait(false);

            _inspection = await MySqlGraphWriteProtection
                .InspectAsync(
                    scope,
                    Binding,
                    OperationBinding.Graph.Key,
                    [],
                    SourceGuard,
                    cancellationToken)
                .ConfigureAwait(false);

            Protection = _inspection.Protection;
            await MySqlGraphVersions
                .RequireAsync(
                    scope,
                    Protection,
                    OperationBinding,
                    GraphVersionRole.Instance,
                    OperationBinding.Graph.Key,
                    cancellationToken)
                .ConfigureAwait(false);

            _stage = new MySqlGraphBulkInputStage<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation>(
                scope,
                _request,
                _references);

            await _stage
                .FillAsync(Protection, cancellationToken)
                .ConfigureAwait(false);

            SealSourceBefore();
            await VerifyProofsAsync(null, cancellationToken)
                .ConfigureAwait(false);

            return _stage;
        }

        public override async ValueTask DisposeAsync()
        {
            Exception? failure = null;

            try
            {
                if (_stage is not null)
                {
                    await _stage
                        .DisposeAsync()
                        .ConfigureAwait(false);
                }
            }
            catch (Exception cleanup)
            {
                failure = cleanup;
            }

            failure = GraphReadCleanup.Capture(_inspection, failure);

            try
            {
                await base
                    .DisposeAsync()
                    .ConfigureAwait(false);
            }
            catch (Exception cleanup)
            {
                failure = GraphReadCleanup.Combine(failure, cleanup);
            }

            GraphReadCleanup.Throw(failure);
        }
    }
}
