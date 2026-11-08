namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Shares mapping/request qualification between support inspection and actual execution.</summary>
internal static class GraphQueryQualification
{
    /// <summary>Checks only immutable declarations; it neither translates by executing nor probes host state.</summary>
    internal static GraphSupport Inspect<TGraphKey, TNodeKey, TEdgeKey>(
        GraphReadRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        bool temporalJourney = false
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        request.Binding.Validate();
        var descriptor = request.Binding.Descriptor;
        var requirements = new List<GraphSupportRequirement>();

        if (!temporalJourney
            && request is { ExplicitStructural: false, AsOfUtc: null }
            && HasTemporalMapping(descriptor))
        {
            requirements.Add(new GraphSupportRequirement("ExplicitStructuralViewRequired"));
        }

        ValidateDataPredicates(
            descriptor,
            request.NodeDataPredicates,
            GraphSourceKind.Node,
            "MappedNodeDataRequired",
            requirements);

        ValidateDataPredicates(
            descriptor,
            request.EdgeDataPredicates,
            GraphSourceKind.Edge,
            "MappedEdgeDataRequired",
            requirements);

        return requirements.Count == 0
            ? GraphSupport.Supported
            : new GraphSupport(GraphSupportStatus.Unsupported, requirements);
    }

    /// <summary>Combines independent prerequisite dimensions without replacing the native route qualifier.</summary>
    internal static GraphSupport Combine(
        GraphSupport common,
        GraphSupport native
    )
    {
        if (common.Status is GraphSupportStatus.Supported
            && common.Requirements.Count == 0)
        {
            return native;
        }

        if (native.Status is GraphSupportStatus.Supported
            && native.Requirements.Count == 0)
        {
            return common;
        }

        var status = Rank(common.Status) >= Rank(native.Status)
            ? common.Status
            : native.Status;

        var requirements = new List<GraphSupportRequirement>();
        var codes = new HashSet<string>(StringComparer.Ordinal);

        // WHY: De-duplicate requirements in first-seen order while updating the shared code set.
        // ReSharper disable once LoopCanBeConvertedToQuery
        foreach (var requirement in common.Requirements.Concat(native.Requirements))
        {
            if (codes.Add(requirement.Code))
            {
                requirements.Add(requirement);
            }
        }

        return new GraphSupport(status, requirements);
    }

    /// <summary>Rejects unqualified metadata; native execution still verifies conditional host prerequisites.</summary>
    internal static void EnsureExecutable(
        GraphSupport support
    )
    {
        if (support.Status is GraphSupportStatus.Unsupported or GraphSupportStatus.Undetermined)
        {
            throw new GraphQueryException(
                support.Status is GraphSupportStatus.Unsupported
                    ? GraphQueryFailureReason.UnsupportedCombination
                    : GraphQueryFailureReason.QualificationUndetermined,
                "The complete structural request does not have a qualified execution route.");
        }
    }

    private static int Rank(
        GraphSupportStatus status
    ) => status switch
    {
        GraphSupportStatus.Supported => 0,
        GraphSupportStatus.Conditional => 1,
        GraphSupportStatus.Undetermined => 2,
        GraphSupportStatus.Unsupported => 3,
        _ => throw new ArgumentOutOfRangeException(nameof(status)),
    };

    private static bool HasTemporalMapping(
        GraphModelDescriptor descriptor
    ) => descriptor.TimePolicy is not null
        || descriptor.Sources
            .Any(source => source.Kind is GraphSourceKind.Window
                    or GraphSourceKind.Recurrence
                    or GraphSourceKind.DurationSection
                || source.Roles
                    .Any(role => role.Kind is GraphRoleKind.ValidityStart
                        or GraphRoleKind.ValidityEnd
                        or GraphRoleKind.ValidityPresence
                        or GraphRoleKind.RecurrenceRead
                        or GraphRoleKind.DurationRead
                        or GraphRoleKind.DurationConstant));

    private static void ValidateDataPredicates(
        GraphModelDescriptor descriptor,
        IReadOnlyList<GraphTraversalDataPredicate> predicates,
        GraphSourceKind kind,
        string code,
        List<GraphSupportRequirement> requirements
    )
    {
        // WHY: Inspect indexed predicate declarations and stop at the first unmapped entity type.
        // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
        for (var index = 0; index < predicates.Count; index++)
        {
            var entityType = predicates[index].EntityType;

            // WHY: Host-owned and participation populations supply node data with distinct lifecycle roles.
            var mapped = descriptor.Sources
                .Any(source => (source.Kind == kind
                        || (kind is GraphSourceKind.Node && source.Kind is GraphSourceKind.HostNode))
                    && (source.Metadata.ClrType == entityType
                        || source.Roles
                            .Any(role => role.Kind is GraphRoleKind.EntityProjection && role.ValueType == entityType)));

            if (!mapped)
            {
                requirements.Add(new GraphSupportRequirement(code));

                return;
            }
        }
    }
}
