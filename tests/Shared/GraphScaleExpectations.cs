namespace Doka.Graph.Testing;

/// <summary>Checks the shared workload contract without a test-framework or measurement dependency.</summary>
internal static class GraphScaleExpectations
{
    /// <summary>Returns the first violated semantic field, or null for the complete expected result.</summary>
    internal static string? Mismatch(
        GraphScaleOutcome result,
        int edges
    )
    {
        var mismatch = result switch
        {
            { Cold.Forward: false } => "cold forward reachability",
            { Cold.Reverse: true } => "cold reverse reachability",
            { Cold.Hops: not 2 } => "cold shortest hops",
            _ when result.Warm != result.Cold => "warm read",
            _ when result.Final != result.Cold => "final read",
            _ when result.Neighbors != edges - 2L => "neighbor count",
            { PageSize: not 50 } => "page size",
            _ when result.TotalCount != edges - 2L => "page total count",
            { PageKeys.Length: not 50 } => "page key count",
            { Added: not GraphAddOutcome.Added } => "local insertion",
            { Removed: not GraphRemoveOutcome.Removed } => "local removal",
            { ShortcutHops: not 1 } => "shortcut hops",
            { HostAdded: not 1 } => "Host insertion",
            { HostUpdated: not 1 } => "Host update",
            { HostRemoved: not 1 } => "Host removal",
            { HostVisible: false } => "Host insertion visibility",
            { HostReplacementVisible: false } => "Host replacement visibility",
            _ when result.AuthoritativeEdges != edges => "authoritative edge count",
            _ when result.AuthoritativeNodes != edges + 4L => "authoritative node count",
            _ => null,
        };

        if (mismatch is not null)
        {
            return mismatch;
        }

        // WHY: Compare each returned key with its expected ordinal and report the first mismatch.
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < result.PageKeys.Length; index++)
        {
            if (result.PageKeys[index] != index + 6L)
            {
                return "page key order and identity";
            }
        }

        return null;
    }
}
