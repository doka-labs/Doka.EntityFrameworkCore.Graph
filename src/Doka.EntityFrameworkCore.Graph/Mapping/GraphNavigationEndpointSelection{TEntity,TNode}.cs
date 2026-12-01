namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Checks endpoint expression types at construction rather than through a public role bag.</summary>
internal sealed class GraphNavigationEndpointSelection<TEntity, TNode> : GraphNavigationEndpointSelection
    where TNode : class
{
    internal GraphNavigationEndpointSelection(
        Expression<Func<TEntity, TNode>> navigation
    ) : base(typeof(TEntity), typeof(TNode), navigation) { }
}
