namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Produces bounded explicit-scope inspection and preview results without repairing observed data.</summary>
internal static class GraphRelationalMaintenance
{
    private static readonly GraphMaintenanceObservation s_observation = new(
        GraphMaintenanceReadBasis.QualifiedWriteScope,
        "The existing Host transaction protects the complete captured graph source and derived-table closure.");

    internal static async ValueTask<GraphValidationReport<TGraphKey, TNodeKey, TEdgeKey>> InspectAsync
        <TGraphKey, TNodeKey, TEdgeKey>(
            GraphRelationalMutationStore store,
            GraphMutationBinding<TGraphKey> binding,
            GraphValidationOptions options,
            CancellationToken cancellationToken
        )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        options.Validate();
        using var findings = new Findings<TGraphKey, TNodeKey, TEdgeKey>(
            binding.Graph,
            options.MaximumFindings,
            store.Execution);

        var validated = (GraphValidationAreas)0;

        if ((options.Areas & GraphValidationAreas.Structure) != 0)
        {
            await InspectStructureAsync(store, binding, findings, cancellationToken)
                .ConfigureAwait(false);

            validated |= GraphValidationAreas.Structure;
        }

        if ((options.Areas & GraphValidationAreas.ConfiguredValues) != 0)
        {
            // WHY: Use indexed traversal of the source list to inspect frozen source bindings in their existing order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var sourceIndex = 0; sourceIndex < binding.Descriptor.Sources.Count; sourceIndex++)
            {
                var source = binding.Descriptor.Sources[sourceIndex];

                if (!GraphRelationalConfiguredValues.HasValues(source))
                {
                    continue;
                }

                await foreach (var row in store
                    .ReadScanRowsAsync(source, store.GraphKey, null, cancellationToken)

                    // WHY: ReadScanRowsAsync already receives the same token;
                    // keep the enumeration cancellation contract explicit.
                    // ReSharper disable once RedundantWithCancellation
                    .WithCancellation(cancellationToken)
                    .ConfigureAwait(false))
                {
                    using (row)
                    {
                        try
                        {
                            await GraphRelationalConfiguredValues
                                .ValidateOwnerAsync(store, row, cancellationToken)
                                .ConfigureAwait(false);
                        }
                        catch (Exception failure) when (IsDataFailure(failure))
                        {
                            findings.Add(
                                GraphValidationCode.ConfiguredValues,
                                "A participating owner violates its configured graph value contract.");
                        }
                    }
                }
            }

            validated |= GraphValidationAreas.ConfiguredValues;
        }

        if ((options.Areas & GraphValidationAreas.VersionProofs) != 0)
        {
            await GraphRelationalVersions
                .InspectAsync(
                    store,

                    // WHY: InspectAsync awaits every issue callback before this using scope releases findings.
                    // ReSharper disable once AccessToDisposedClosure
                    message => findings.Add(GraphValidationCode.VersionProof, message),
                    cancellationToken)
                .ConfigureAwait(false);

            validated |= GraphValidationAreas.VersionProofs;
        }

        if ((options.Areas & GraphValidationAreas.ConfiguredDerivedStructures) != 0)
        {
            if (binding.Descriptor.Adjacency is not null)
            {
                await InspectDerivedAsync(store, findings, cancellationToken)
                    .ConfigureAwait(false);
            }

            validated |= GraphValidationAreas.ConfiguredDerivedStructures;
        }

        store.Execution.Checkpoint(cancellationToken);

        return findings.Report(options.Areas, validated);
    }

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
                        store.GraphKey,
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

            if (pending)
            {
                blockerCount = checked(blockerCount + 1);

                if (blockers.Count < validation.MaximumFindings)
                {
                    blockers.Add(
                        new GraphValidationIssue<TGraphKey, TNodeKey, TEdgeKey>(
                            GraphValidationCode.HostPrerequisite,
                            new GraphIssueTarget<TGraphKey, TNodeKey, TEdgeKey>.Instance(binding.Graph),
                            "Current online capture or activation must be recovered before another rebuild starts."));
                }
            }
        }

        return new GraphRebuildPlan<TGraphKey, TNodeKey, TEdgeKey>(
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

    private static async ValueTask InspectStructureAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphRelationalMutationStore store,
        GraphMutationBinding<TGraphKey> binding,
        Findings<TGraphKey, TNodeKey, TEdgeKey> findings,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        if (await store
            .TryValidateAdjacencyStructureAsync(cancellationToken)
            .ConfigureAwait(false))
        {
            return;
        }

        // WHY: Use indexed traversal of the source list to validate structural populations in their frozen source
        // order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var sourceIndex = 0; sourceIndex < store.Binding.Descriptor.Sources.Count; sourceIndex++)
        {
            var source = store.Binding.Descriptor.Sources[sourceIndex];

            if (source.Kind is not (GraphSourceKind.Node or GraphSourceKind.HostNode or GraphSourceKind.Edge))
            {
                continue;
            }

            await foreach (var row in store
                .ReadScanRowsAsync(source, store.GraphKey, null, cancellationToken)

                // WHY: ReadScanRowsAsync already receives the same token;
                // keep the enumeration cancellation contract explicit.
                // ReSharper disable once RedundantWithCancellation
                .WithCancellation(cancellationToken)
                .ConfigureAwait(false))
            {
                using (row)
                {
                    try
                    {
                        await ValidateRowAsync<TGraphKey, TNodeKey, TEdgeKey>(store, binding, row, cancellationToken)
                            .ConfigureAwait(false);
                    }
                    catch (Exception failure) when (IsDataFailure(failure))
                    {
                        findings.Add(
                            source.Kind is GraphSourceKind.Edge
                                ? GraphValidationCode.EdgeIdentity
                                : GraphValidationCode.ReferenceIntegrity,
                            "A participating original violates its canonical identity or endpoint contract.");
                    }
                }
            }
        }
    }

    private static async ValueTask ValidateRowAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphRelationalMutationStore store,
        GraphMutationBinding<TGraphKey> binding,
        GraphRelationalMutationRow row,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        if (row.Source.Kind is not GraphSourceKind.Edge)
        {
            var key = await store
                .ReadKeyAsync(row, row.Source.Key!, cancellationToken)
                .ConfigureAwait(false);

            using var found = await GraphRelationalAdjacencyState
                    .FindParticipatingNodeAsync(store, key, cancellationToken)
                    .ConfigureAwait(false)
                ?? throw GraphRelationalAdjacencyState.Invalid(
                    "A mapped canonical node is outside its own participating population.");

            return;
        }

        var reference = await GraphRelationalMutationRows
            .ReferenceAsync<TGraphKey, TNodeKey, TEdgeKey>(
                store,
                binding,
                row,
                cancellationToken)
            .ConfigureAwait(false);

        using var logical = await GraphRelationalMutationRows
                .FindAsync(
                    store,
                    store.GraphKey,
                    GraphSourceKind.Edge,
                    reference.Key,
                    cancellationToken)
                .ConfigureAwait(false)
            ?? throw GraphRelationalAdjacencyState.Invalid("A participating edge is absent from its own identity.");

        using var from = await GraphRelationalAdjacencyState
                .FindParticipatingNodeAsync(
                    store,
                    reference.Source,
                    cancellationToken)
                .ConfigureAwait(false)
            ?? throw GraphRelationalAdjacencyState.Invalid(
                "An original source endpoint is outside the graph population.");

        using var to = await GraphRelationalAdjacencyState
                .FindParticipatingNodeAsync(
                    store,
                    reference.Target,
                    cancellationToken)
                .ConfigureAwait(false)
            ?? throw GraphRelationalAdjacencyState.Invalid(
                "An original target endpoint is outside the graph population.");

        var self = await GraphRelationalMutationRows
            .KeyMatchesAsync(
                store,
                to,
                to.Source.Key!,
                reference.Source,
                cancellationToken)
            .ConfigureAwait(false);

        store.Binding.Descriptor.Rules.ValidateEdge(reference.Kind, self);
    }

    private static async ValueTask InspectDerivedAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphRelationalMutationStore store,
        Findings<TGraphKey, TNodeKey, TEdgeKey> findings,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        var table = GraphRelationalAdjacencyState.Table(store, GraphAdjacencyTableRole.Scope);
        using var header = await GraphRelationalAdjacencyState
            .FindAsync(
                store,
                table,
                GraphRelationalAdjacencyState.Scope(store, table),
                cancellationToken)
            .ConfigureAwait(false);

        try
        {
            if (header is null)
            {
                throw GraphRelationalAdjacencyState.Invalid("Configured adjacency has no initialized coverage scope.");
            }

            await GraphRelationalAdjacencyState
                .RequireHeaderAsync(store, header, cancellationToken)
                .ConfigureAwait(false);

            await foreach (var generation in GraphRelationalAdjacencyState
                .GenerationsAsync(store, cancellationToken)

                // WHY: GenerationsAsync already receives the same token;
                // keep the enumeration cancellation contract explicit.
                // ReSharper disable once RedundantWithCancellation
                .WithCancellation(cancellationToken)
                .ConfigureAwait(false))
            {
                using (generation)
                {
                    await GraphRelationalAdjacencyState
                        .InspectPopulationAsync(
                            store,
                            GraphRelationalAdjacencyState.Number(generation, "Generation"),
                            message => findings.Add(GraphValidationCode.DerivedState, message),
                            cancellationToken)
                        .ConfigureAwait(false);
                }
            }
        }
        catch (GraphMutationRejectedException failure) when (
            failure.Reason is GraphMutationRejectionReason.StateInvariantViolation)
        {
            findings.Add(
                GraphValidationCode.DerivedState,
                "The configured native derived relation is not complete and exact for its authoritative population.");
        }
    }

    private static async ValueTask<long> CountSourcesAsync(
        GraphRelationalMutationStore store,
        Func<GraphSourceDescriptor, bool> select,
        CancellationToken cancellationToken
    )
    {
        long count = 0;
        var sources = store.Binding.Descriptor.Sources;

        for (var index = 0; index < sources.Count; index++)
        {
            var source = sources[index];

            if (!select(source))
            {
                continue;
            }

            await foreach (var row in store
                .ReadScanRowsAsync(source, store.GraphKey, null, cancellationToken)

                // WHY: ReadScanRowsAsync already receives the same token;
                // keep the enumeration cancellation contract explicit.
                // ReSharper disable once RedundantWithCancellation
                .WithCancellation(cancellationToken)
                .ConfigureAwait(false))
            {
                using (row)
                {
                    if (await FirstClaimAsync(store, row, index, cancellationToken)
                        .ConfigureAwait(false))
                    {
                        count = checked(count + 1);
                    }
                }
            }
        }

        return count;
    }

    /// <summary>
    /// Counts overlapping aliases once using native key equality and complete physical correspondence.
    /// </summary>
    private static async ValueTask<bool> FirstClaimAsync(
        GraphRelationalMutationStore store,
        GraphRelationalMutationRow row,
        int position,
        CancellationToken cancellationToken
    )
    {
        var named = row.Source.Kind is not GraphSourceKind.Edge || store.Binding.Descriptor.IsMultigraph;
        var key = named
            ? await store
                .ReadKeyAsync(row, row.Source.Key!, cancellationToken)
                .ConfigureAwait(false)
            : null;

        object? from = null;
        object? to = null;
        EdgeKind? kind = null;

        if (!named)
        {
            from = await store
                .ReadKeyAsync(row, row.Source.SourceKey!, cancellationToken)
                .ConfigureAwait(false);

            to = await store
                .ReadKeyAsync(row, row.Source.TargetKey!, cancellationToken)
                .ConfigureAwait(false);

            kind = await GraphRelationalMutationRows
                .KindAsync(store, row, cancellationToken)
                .ConfigureAwait(false);
        }

        for (var previous = 0; previous < position; previous++)
        {
            var source = store.Binding.Descriptor.Sources[previous];

            if (source.Kind != row.Source.Kind
                && !(source.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode
                    && row.Source.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode))
            {
                continue;
            }

            var predicates = named
                ? null
                : await GraphRelationalMutationRows
                    .StructureAsync(
                        store,
                        source,
                        store.GraphKey,
                        null,
                        from,
                        to,
                        kind,
                        cancellationToken)
                    .ConfigureAwait(false);

            if (!named
                && predicates is null)
            {
                continue;
            }

            await foreach (var prior in store
                .ReadRowsAsync(
                    source,
                    store.GraphKey,
                    named
                        ? source.Key
                        : null,
                    key,
                    predicates,
                    cancellationToken)

                // WHY: ReadRowsAsync already receives the same token;
                // keep the enumeration cancellation contract explicit.
                // ReSharper disable once RedundantWithCancellation
                .WithCancellation(cancellationToken)
                .ConfigureAwait(false))
            {
                using (prior)
                {
                    if (await GraphRelationalMutationRows
                        .SamePhysicalAsync(store, row, prior, cancellationToken)
                        .ConfigureAwait(false))
                    {
                        return false;
                    }
                }
            }
        }

        return true;
    }

    private static bool IsDataFailure(
        Exception failure
    ) => failure is
            GraphMutationRejectedException { Reason: GraphMutationRejectionReason.StateInvariantViolation }
            or GraphReferenceException
            or GraphTimeException
            or GraphRecurrenceException
            or GraphDurationException
            or GraphCostContractException
            or GraphCostRangeException
        || failure.GetType() == typeof(GraphException);

    private sealed class Findings<TGraphKey, TNodeKey, TEdgeKey> : IDisposable
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        private readonly Dictionary<GraphValidationCode, long> _counts;
        private readonly GraphExecutionScope _execution;
        private readonly GraphReference<TGraphKey> _graph;
        private readonly int _maximum;

        private readonly List<GraphValidationIssue<TGraphKey, TNodeKey, TEdgeKey>> _sample;
        private long _total;

        public Findings(
            GraphReference<TGraphKey> graph,
            int maximum,
            GraphExecutionScope execution
        )
        {
            _graph = graph;
            _maximum = maximum;
            _execution = execution;
            _sample = [];
            _counts = [];
        }

        public void Dispose()
        {
            _execution.Release(_sample.Count);
            _sample.Clear();
        }

        internal void Add(
            GraphValidationCode code,
            string message
        )
        {
            _total = checked(_total + 1);
            _counts[code] = _counts.GetValueOrDefault(code) + 1;

            if (_sample.Count >= _maximum)
            {
                return;
            }

            _execution.Retain(1);

            try
            {
                _sample.Add(
                    new GraphValidationIssue<TGraphKey, TNodeKey, TEdgeKey>(
                        code,
                        new GraphIssueTarget<TGraphKey, TNodeKey, TEdgeKey>.Instance(_graph),
                        message));
            }
            catch
            {
                _execution.Release(1);

                throw;
            }
        }

        internal GraphValidationReport<TGraphKey, TNodeKey, TEdgeKey> Report(
            GraphValidationAreas requested,
            GraphValidationAreas validated
        ) => new(
            _graph,
            requested,
            validated,
            s_observation,
            _sample,
            _counts
                .Select(pair => new GraphValidationIssueCount(pair.Key, GraphCount.Exact(pair.Value)))
                .ToArray(),
            _total);
    }
}
