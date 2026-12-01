namespace Doka.EntityFrameworkCore.Graph;

public sealed partial class GraphMutationWriter<TGraphKey, TNodeKey, TEdgeKey>
{
    /// <summary>Selects a qualified set of original edge references for atomic deletion.</summary>
    /// <param name="predicate">The native reference predicate defining this selection.</param>
    /// <returns>An immutable edge deletion description.</returns>
    public GraphEdgeSelection<TGraphKey, TNodeKey, TEdgeKey> EdgesWhere(
        Expression<Func<EdgeReference<TGraphKey, TNodeKey, TEdgeKey>, bool>> predicate
    )
    {
        Binding.Validate();
        ArgumentNullException.ThrowIfNull(predicate);

        return new GraphEdgeSelection<TGraphKey, TNodeKey, TEdgeKey>(Binding, predicate, []);
    }
}
