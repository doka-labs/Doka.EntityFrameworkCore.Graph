namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Exercises captured ordered views against a process tree and genuine native SQLite generations.</summary>
public sealed partial class GraphOrderedIndexSnapshotTests
{
    private static async Task<List<long>> KeysAsync(
        GraphNodeIndexQuery<GraphOrderedEntry<int, long, long?>> query,
        CancellationToken cancellationToken
    )
    {
        List<long> keys = [];

        // WHY: Preserve the explicit consumer-demand token while ReadAsync also captures the operation token.
        // ReSharper disable once RedundantWithCancellation
        await foreach (var row in query
            .ReadAsync(cancellationToken)
            .WithCancellation(cancellationToken)
            .ConfigureAwait(false))
        {
            keys.Add(row.Reference.Key);
        }

        return keys;
    }
}
