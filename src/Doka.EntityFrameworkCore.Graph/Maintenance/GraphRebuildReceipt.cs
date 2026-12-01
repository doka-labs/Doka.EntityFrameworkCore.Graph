namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Reports completed rebuild work without claiming the Host's outer commit.</summary>
/// <typeparam name="TGraphKey">The complete graph-instance key type.</typeparam>
[PublicAPI]
public sealed class GraphRebuildReceipt<TGraphKey>
    where TGraphKey : notnull
{
    internal GraphRebuildReceipt(
        GraphReference<TGraphKey> graph,
        GraphRebuildMode mode,
        IReadOnlyList<GraphDerivedStructure> targets
    )
    {
        ArgumentNullException.ThrowIfNull(targets);
        graph.EnsureValid();
        Graph = graph;
        Mode = mode;

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        Targets = Array.AsReadOnly(targets.ToArray());
    }

    /// <summary>Gets the complete instance addressed by the completed work.</summary>
    public GraphReference<TGraphKey> Graph { get; }

    /// <summary>Gets the procedure actually used.</summary>
    public GraphRebuildMode Mode { get; }

    /// <summary>Gets the configured derived targets addressed by the operation.</summary>
    public IReadOnlyList<GraphDerivedStructure> Targets { get; }
}
