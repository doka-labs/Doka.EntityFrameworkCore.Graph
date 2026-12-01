namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphAdjacencyRebuild
{
    private sealed class ValidationUnit<TGraphKey, TNodeKey, TEdgeKey>
        : Unit<TGraphKey, GraphValidationReport<TGraphKey, TNodeKey, TEdgeKey>>
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        private readonly GraphValidationOptions _options;

        internal ValidationUnit(
            GraphMutationBinding<TGraphKey> binding,
            GraphValidationOptions options,
            CancellationToken cancellationToken
        ) : base(binding, execution: null, cancellationToken: cancellationToken)
        {
            _options = options;
        }

        public override async ValueTask<GraphValidationReport<TGraphKey, TNodeKey, TEdgeKey>> ExecuteAsync(
            MySqlGraphMutationScope scope,
            CancellationToken cancellationToken
        )
        {
            var required = await PrepareAsync(scope, _options.Areas, cancellationToken)
                .ConfigureAwait(false);

            var acquisition = await MySqlGraphWriteProtection
                .InspectAsync(
                    scope,
                    Binding,
                    Request.Graph.Key,
                    required,
                    SourceGuard,
                    cancellationToken,
                    PrivateStorage)
                .ConfigureAwait(false);

            RememberAcquisition(acquisition);
            using var inspection = await MySqlGraphAdjacencyValidation
                .InspectAsync<TGraphKey, TNodeKey, TEdgeKey>(
                    Request,
                    acquisition,
                    _options,
                    cancellationToken)
                .ConfigureAwait(false);

            await FinishSourcesAsync(cancellationToken)
                .ConfigureAwait(false);

            return inspection.Report;
        }
    }

    private sealed class PreviewUnit<TGraphKey, TNodeKey, TEdgeKey>
        : Unit<TGraphKey, GraphRebuildPlan<TGraphKey, TNodeKey, TEdgeKey>>
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        private readonly GraphRebuildMode _mode;

        internal PreviewUnit(
            GraphMutationBinding<TGraphKey> binding,
            GraphRebuildMode mode,
            CancellationToken cancellationToken
        ) : base(binding, execution: null, cancellationToken: cancellationToken)
        {
            _mode = mode;
        }

        public override async ValueTask<GraphRebuildPlan<TGraphKey, TNodeKey, TEdgeKey>> ExecuteAsync(
            MySqlGraphMutationScope scope,
            CancellationToken cancellationToken
        )
        {
            var required = await PrepareAsync(scope, RebuildAreas, cancellationToken)
                .ConfigureAwait(false);

            var acquisition = await MySqlGraphWriteProtection
                .InspectAsync(
                    scope,
                    Binding,
                    Request.Graph.Key,
                    required,
                    SourceGuard,
                    cancellationToken,
                    PrivateStorage)
                .ConfigureAwait(false);

            RememberAcquisition(acquisition);
            var validationOptions = new GraphValidationOptions { Areas = RebuildAreas };
            using var inspection = await MySqlGraphAdjacencyValidation
                .InspectAsync<TGraphKey, TNodeKey, TEdgeKey>(
                    Request,
                    acquisition,
                    validationOptions,
                    cancellationToken)
                .ConfigureAwait(false);

            await FinishSourcesAsync(cancellationToken)
                .ConfigureAwait(false);

            var report = inspection.Report;
            var online = _mode is GraphRebuildMode.Online;
            var blockers = report
                .Findings
                .Where(finding => online
                    || finding.Code is not GraphValidationCode.DerivedState)
                .ToList();

            var blocked = report
                .FindingCounts
                .Where(count => online
                    || count.Code is not GraphValidationCode.DerivedState)
                .Sum(count => count.Count.Value ?? 0);

            if (online && acquisition.Header.Exists)
            {
                var ownership = await acquisition
                    .Protection
                    .GenerationState
                    .ObserveOnlineAsync(null, cancellationToken)
                    .ConfigureAwait(false);

                if (!ownership.IsCoherent
                    || ownership.Recovery is not GraphRecoveryRequirement.NotRequired)
                {
                    blocked = checked(blocked + 1);

                    if (blockers.Count < validationOptions.MaximumFindings)
                    {
                        blockers.Add(
                            new GraphValidationIssue<TGraphKey, TNodeKey, TEdgeKey>(
                                GraphValidationCode.HostPrerequisite,
                                new GraphIssueTarget<TGraphKey, TNodeKey, TEdgeKey>.Instance(Request.Graph),
                                "Recover the existing online ownership before preparing another replacement."));
                    }
                }
            }

            return new GraphRebuildPlan<TGraphKey, TNodeKey, TEdgeKey>(
                Request.Graph,
                _mode,
                report.Observation,
                Targets(Request.Descriptor),
                true switch
                {
                    _ when Request.Descriptor.Adjacency is null => GraphRebuildReadiness.NoConfiguredTargets,
                    _ when blocked != 0 => GraphRebuildReadiness.Blocked,
                    _ => GraphRebuildReadiness.Ready,
                },
                blockers,
                blocked,
                GraphCount.Unknown,
                GraphCount.Unknown,
                GraphCount.Unknown);
        }
    }

    private sealed class RebuildUnit<TGraphKey, TNodeKey, TEdgeKey> : Unit<TGraphKey, GraphRebuildReceipt<TGraphKey>>
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        internal RebuildUnit(
            GraphMutationBinding<TGraphKey> binding,
            CancellationToken cancellationToken
        )
            : base(binding, execution: null, cancellationToken: cancellationToken) { }

        public override async ValueTask<GraphRebuildReceipt<TGraphKey>> ExecuteAsync(
            MySqlGraphMutationScope scope,
            CancellationToken cancellationToken
        )
        {
            var required = await PrepareAsync(scope, RebuildAreas, cancellationToken)
                .ConfigureAwait(false);

            if (Request.Descriptor.Adjacency is null)
            {
                RememberAcquisition(
                    await MySqlGraphWriteProtection
                        .InspectAsync(
                            scope,
                            Binding,
                            Request.Graph.Key,
                            required,
                            SourceGuard,
                            cancellationToken,
                            PrivateStorage)
                        .ConfigureAwait(false));

                await FinishSourcesAsync(cancellationToken)
                    .ConfigureAwait(false);

                return new GraphRebuildReceipt<TGraphKey>(Request.Graph, GraphRebuildMode.WritePaused, []);
            }

            var acquisition = await MySqlGraphWriteProtection
                .AcquireRebuildAsync(
                    scope,
                    Binding,
                    Request.Graph.Key,
                    required,
                    SourceGuard,
                    cancellationToken,
                    PrivateStorage)
                .ConfigureAwait(false);

            RememberAcquisition(acquisition);
            await BuildAsync<TGraphKey, TNodeKey, TEdgeKey>(Request, acquisition, cancellationToken)
                .ConfigureAwait(false);

            await FinishSourcesAsync(cancellationToken)
                .ConfigureAwait(false);

            return new GraphRebuildReceipt<TGraphKey>(
                Request.Graph,
                GraphRebuildMode.WritePaused,
                Targets(Request.Descriptor));
        }
    }
}
