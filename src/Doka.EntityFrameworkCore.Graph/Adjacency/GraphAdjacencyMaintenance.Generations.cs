namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphAdjacencyMaintenance
{
    internal static void RequireGenerationCounter(
        ulong generation,
        ulong maximum
    )
    {
        if (generation == 0
            || generation >= maximum)
        {
            throw ContributionFailure("The native private generation allocator is exhausted.");
        }
    }

    internal static void RequireAllocationAfterRetained(
        ulong retained,
        ulong generation
    )
    {
        if (retained >= generation)
        {
            throw ContributionFailure("The private generation allocator would reuse a retained identity.");
        }
    }

    // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core and
    // ADO.NET exchange them as object.
    internal static Dictionary<IProperty, object?> GenerationRow<TColumns>(
        Dictionary<IProperty, object?> scope,
        TColumns columns,
        ulong generation,
        GraphRelationalAdjacencyShape shape
    )
        where TColumns : struct, IGraphAdjacencyColumnValues
    {
        scope[columns.Property("Generation")] = generation;
        scope.Add(columns.Property("ShapeFormat"), shape.Format);
        scope.Add(columns.Property("ShapeDigest"), shape.Digest.ToArray());
        scope.Add(columns.Property("ShapeDocument"), shape.Document.ToArray());
        scope.Add(columns.Property("CoverageValidated"), (byte)0);

        return scope;
    }

    // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core and
    // ADO.NET exchange them as object.
    internal static Dictionary<IProperty, object?> TargetAllocation<TColumns>(
        TColumns columns,
        ulong generation,
        GraphRelationalAdjacencyShape shape,
        bool resetOnline
    )
        where TColumns : struct, IGraphAdjacencyColumnValues
    {
        var assignments = new Dictionary<IProperty, object?>
        {
            [columns.Property("NextGeneration")] = checked(generation + 1),
            [columns.Property("TargetGeneration")] = generation,
            [columns.Property("TargetShape")] = shape.Digest.ToArray(),
        };

        if (resetOnline)
        {
            foreach (var name in s_onlineFences)
            {
                assignments.Add(columns.Property(name), null);
            }
        }

        return assignments;
    }

    internal static bool IsRetiringOnlineOwnership(
        GraphOnlineRebuildObservation observed
    ) => observed is
    {
        MatchesOperation: true,
        IsCoherent: true,
        Stage: GraphOnlineRebuildStage.Cleaning,
        Activation: GraphRebuildActivationState.ReplacementActive,
    };
}
