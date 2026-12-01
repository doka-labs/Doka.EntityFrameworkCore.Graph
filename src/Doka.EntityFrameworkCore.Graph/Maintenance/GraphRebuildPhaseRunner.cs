namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Runs one online rebuilding phase inside an explicitly completed Host transaction.</summary>
/// <typeparam name="TGraphKey">The complete graph-instance key type.</typeparam>
/// <typeparam name="TNodeKey">The canonical node-key type.</typeparam>
/// <typeparam name="TEdgeKey">The logical edge-key type.</typeparam>
/// <param name="phase">The current invocation-owned phase.</param>
/// <param name="cancellationToken">The phase token, independent for required recovery.</param>
/// <returns>A task completing after the Host commits or rolls back its phase transaction.</returns>
[PublicAPI]
public delegate Task GraphRebuildPhaseRunner<TGraphKey, TNodeKey, TEdgeKey>(
    GraphRebuildPhase<TGraphKey, TNodeKey, TEdgeKey> phase,
    CancellationToken cancellationToken
)
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull;
