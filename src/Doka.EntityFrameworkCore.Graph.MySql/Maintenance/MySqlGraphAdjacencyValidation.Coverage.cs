namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphAdjacencyValidation
{
    private static void InspectCoverage<TGraphKey, TNodeKey, TEdgeKey>(
        MySqlGraphWriteProtection.MaintenanceScope scope,
        Collector<TGraphKey, TNodeKey, TEdgeKey> collector
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        if (scope.Protection.Descriptor.Adjacency is null)
        {
            return;
        }

        var header = scope.Header;

        if (!header.Exists
            || header.ActiveGeneration is null
            || header.ActiveProof != 1
            || header.ActiveShape is not { } activeShape
            || !activeShape.Span.SequenceEqual(scope.ShapeDigest.Span))
        {
            collector.Add(
                GraphValidationCode.DerivedState,
                "The configured adjacency has no complete current active coverage tuple.");
        }

        if (header.Exists)
        {
            var nextProperty = scope
                .Protection
                .Table(GraphAdjacencyTableRole.Scope)
                .Property("NextGeneration");

            if (!header.BeforeValues.TryGetValue(nextProperty, out var counter)
                || counter is not ulong next
                || next is 0 or ulong.MaxValue
                || scope.ObservedGenerations.Any(row => row.Generation >= next))
            {
                collector.Add(
                    GraphValidationCode.HostPrerequisite,
                    "The retained generation counter is exhausted or cannot allocate a new unreused identity.");
            }
        }

        if (header.TargetGeneration is not null)
        {
            collector.Add(
                GraphValidationCode.HostPrerequisite,
                "An unfinished target requires its coordinated recovery before ordinary rebuild publication.");
        }

        var foundActive = false;

        // WHY: Report scope.ObservedGenerations validation issues in traversal order through the existing bounded
        // collector.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < scope.ObservedGenerations.Count; index++)
        {
            var observed = scope.ObservedGenerations[index];
            foundActive |= observed.Generation == header.ActiveGeneration;

            if (observed.Generation == 0
                || !observed.ShapeMatches)
            {
                collector.Add(
                    GraphValidationCode.HostPrerequisite,
                    "Invalid retained metadata or an incompatible decoder requires coordinated recovery or migration.");
            }
            else if (observed.Coverage != 1)
            {
                collector.Add(
                    GraphValidationCode.DerivedState,
                    "A retained compatible generation has incomplete validated coverage.");
            }
        }

        if (header.ActiveGeneration is not null
            && !foundActive)
        {
            collector.Add(
                GraphValidationCode.DerivedState,
                "The active generation is absent from the retained generation relation.");
        }
    }
}
