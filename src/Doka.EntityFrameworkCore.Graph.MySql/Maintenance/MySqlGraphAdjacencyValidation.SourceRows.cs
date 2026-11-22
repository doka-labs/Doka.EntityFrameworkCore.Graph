namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphAdjacencyValidation
{
    /// <summary>Inspects a native aggregate after its dependency and transition have been charged.</summary>
    private static void InspectSourceRow<TGraphKey, TNodeKey, TEdgeKey>(
        DbDataReader native,
        GraphSourceDescriptor source,
        MySqlGraphWriteProtection protection,
        Collector<TGraphKey, TNodeKey, TEdgeKey> collector,
        MySqlGraphWriteProtection.CurrentPage page,
        bool[] seen
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        var ordinal = native.GetInt32(0);

        if ((uint)ordinal >= (uint)seen.Length
            || seen[ordinal])
        {
            collector.Add(
                GraphValidationCode.ReferenceIntegrity,
                "An original resolves to multiple complete native principal tuples.");

            return;
        }

        seen[ordinal] = true;

        if (source.Kind is not GraphSourceKind.Edge)
        {
            if (native.GetInt64(1) != 1
                || native.GetInt64(2) != 1)
            {
                collector.Add(
                    GraphValidationCode.DerivedState,
                    "A participating node lacks its one positive complete native compact mapping.",
                    collector.Target(page, ordinal, null));
            }

            return;
        }

        if (ReadArcs(native, protection.Descriptor.Rules, collector, page, ordinal)
            is not { } arcs)
        {
            return;
        }

        InspectSourceContribution(native, protection.Descriptor, collector, page, ordinal, arcs.Count);
    }

    /// <summary>Decodes one complete contribution and reports its ordered native defects.</summary>
    private static void InspectSourceContribution<TGraphKey, TNodeKey, TEdgeKey>(
        DbDataReader native,
        GraphModelDescriptor descriptor,
        Collector<TGraphKey, TNodeKey, TEdgeKey> collector,
        MySqlGraphWriteProtection.CurrentPage page,
        int ordinal,
        int orientations
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        var evidence = ReadContributionEvidence(native);
        var defects = GraphAdjacencyMaintenance.InspectContribution(evidence, descriptor.IsMultigraph, orientations);
        ReportContributionDefects(defects, native, collector, page, ordinal);
    }

    /// <summary>Reads the fixed native scalar layout in its existing left-to-right order.</summary>
    private static GraphAdjacencyAggregateEvidence ReadContributionEvidence(
        DbDataReader native
    ) => new(
        native.GetInt64(4),
        native.GetInt64(5),
        native.GetInt64(6),
        native.GetInt64(7),
        native.GetInt64(8),
        native.GetInt64(9),
        native.GetInt64(10),
        native.GetInt64(11));

    /// <summary>Reports only actual defects, keeping each native direction read lazy and in finding order.</summary>
    private static void ReportContributionDefects<TGraphKey, TNodeKey, TEdgeKey>(
        GraphAdjacencyContributionDefect defects,
        DbDataReader native,
        Collector<TGraphKey, TNodeKey, TEdgeKey> collector,
        MySqlGraphWriteProtection.CurrentPage page,
        int ordinal
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        if ((defects & GraphAdjacencyContributionDefect.Orientations) != 0)
        {
            collector.Add(
                GraphValidationCode.DerivedState,
                "A participating original differs from its complete native orientation relation.",
                collector.Target(
                    page,
                    ordinal,
                    native.GetBoolean(2)
                        ? EdgeKind.Directed
                        : EdgeKind.Undirected));
        }

        if ((defects & GraphAdjacencyContributionDefect.OwnerOrMap) != 0)
        {
            collector.Add(
                GraphValidationCode.DerivedState,
                "A participating original lacks its exact native owner or positive original mapping.",
                collector.Target(
                    page,
                    ordinal,
                    native.GetBoolean(2)
                        ? EdgeKind.Directed
                        : EdgeKind.Undirected));
        }
    }

    /// <summary>Reports missing endpoint tuples only after the complete single native result set is consumed.</summary>
    private static void InspectMissingSourceRows<TGraphKey, TNodeKey, TEdgeKey>(
        bool[] seen,
        Collector<TGraphKey, TNodeKey, TEdgeKey> collector
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        foreach (var present in seen)
        {
            if (!present)
            {
                collector.Add(
                    GraphValidationCode.ReferenceIntegrity,
                    "A participating original has an absent physical endpoint or principal tuple.");
            }
        }
    }
}
