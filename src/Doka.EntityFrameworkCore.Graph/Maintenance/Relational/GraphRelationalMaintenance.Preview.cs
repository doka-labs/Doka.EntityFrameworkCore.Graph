namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal static partial class GraphRelationalMaintenance
{
    internal static async ValueTask<GraphRebuildPlan<TGraphKey, TNodeKey, TEdgeKey>> PreviewAsync
        <TGraphKey, TNodeKey, TEdgeKey>(
            GraphRelationalMutationStore store,
            GraphMutationBinding<TGraphKey> binding,
            GraphRebuildMode mode,
            CancellationToken cancellationToken
        )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        var validation = new GraphValidationOptions
        {
            Areas = mode is GraphRebuildMode.Online
                ? GraphValidationAreas.Structure | GraphValidationAreas.ConfiguredDerivedStructures
                : GraphValidationAreas.Structure,
        };

        var report = await InspectAsync<TGraphKey, TNodeKey, TEdgeKey>(store, binding, validation, cancellationToken)
            .ConfigureAwait(false);

        var nodes = await CountSourcesAsync(
                store,
                source =>
                    source.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode,
                cancellationToken)
            .ConfigureAwait(false);

        var edges = await CountSourcesAsync(store, source => source.Kind is GraphSourceKind.Edge, cancellationToken)
            .ConfigureAwait(false);

        long derived = 0;

        if (binding.Descriptor.Adjacency is { } adjacency)
        {
            // WHY: Use indexed traversal of the role list to count configured values and derived tables in their frozen
            // descriptor order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var roleIndex = 0; roleIndex < adjacency.Tables.Count; roleIndex++)
            {
                var role = adjacency.Tables[roleIndex];

                if (role.Role is GraphAdjacencyTableRole.Scope or GraphAdjacencyTableRole.Generation)
                {
                    continue;
                }

                var source = GraphRelationalAdjacencyState.Table(store, role.Role);

                await foreach (var row in store
                    .ReadScanRowsAsync(
                        source,
                        GraphRelationalAdjacencyState.Scope(store, source),
                        cancellationToken)

                    // WHY: ReadScanRowsAsync already receives the same token;
                    // keep the enumeration cancellation contract explicit.
                    // ReSharper disable once RedundantWithCancellation
                    .WithCancellation(cancellationToken)
                    .ConfigureAwait(false))
                {
                    row.Dispose();
                    derived = checked(derived + 1);
                }
            }
        }

        var configured = binding.Descriptor.Adjacency is not null;
        var blockers = report.Findings.ToList();
        var blockerCount = report.TotalFindingCount.Value!.Value;

        if (configured && mode is GraphRebuildMode.Online)
        {
            var header = GraphRelationalAdjacencyState.Table(store, GraphAdjacencyTableRole.Scope);
            using var owner = await GraphRelationalAdjacencyState
                .FindAsync(
                    store,
                    header,
                    GraphRelationalAdjacencyState.Scope(store, header),
                    cancellationToken)
                .ConfigureAwait(false);

            if (IsOnlinePending(owner, header))
            {
                blockerCount = checked(blockerCount + 1);
                AddOnlineBlocker(blockers, validation, binding);
            }
        }

        return CreatePlan(
            binding,
            mode,
            configured,
            blockers,
            blockerCount,
            nodes,
            edges,
            derived);
    }

    private static bool IsOnlinePending(
        GraphRelationalMutationRow? owner,
        GraphSourceDescriptor header
    )
    {
        var pending = owner?.Value(GraphRelationalAdjacencyState.Property(header, "TargetGeneration")) is not null;

        try
        {
            pending |= GraphRelationalAdjacencyState.ObserveOnline(owner, null)
                    .Recovery is not
                GraphRecoveryRequirement.NotRequired;
        }
        catch (GraphMutationRejectedException failure) when (failure.Reason is
            GraphMutationRejectionReason.StateInvariantViolation)
        {
            pending = true;
        }

        return pending;
    }

    private static void AddOnlineBlocker<TGraphKey, TNodeKey, TEdgeKey>(
        List<GraphValidationIssue<TGraphKey, TNodeKey, TEdgeKey>> blockers,
        GraphValidationOptions validation,
        GraphMutationBinding<TGraphKey> binding
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        if (blockers.Count < validation.MaximumFindings)
        {
            blockers.Add(
                new GraphValidationIssue<TGraphKey, TNodeKey, TEdgeKey>(
                    GraphValidationCode.HostPrerequisite,
                    new GraphIssueTarget<TGraphKey, TNodeKey, TEdgeKey>.Instance(binding.Graph),
                    "Current online capture or activation must be recovered before another rebuild starts."));
        }
    }

    private static GraphRebuildPlan<TGraphKey, TNodeKey, TEdgeKey> CreatePlan<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphRebuildMode mode,
        bool configured,
        List<GraphValidationIssue<TGraphKey, TNodeKey, TEdgeKey>> blockers,
        long blockerCount,
        long nodes,
        long edges,
        long derived
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => new(
        binding.Graph,
        mode,
        s_observation,
        configured
            ? [new GraphDerivedStructure(binding.Descriptor.Identity)]
            : [],
        true switch
        {
            _ when !configured => GraphRebuildReadiness.NoConfiguredTargets,
            _ when blockerCount == 0 => GraphRebuildReadiness.Ready,
            _ => GraphRebuildReadiness.Blocked,
        },
        blockers,
        blockerCount,
        GraphCount.Exact(nodes),
        GraphCount.Exact(edges),
        GraphCount.Exact(derived));
}
