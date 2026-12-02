namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphMutationExecutor
{
    public GraphVersionIdentityValues<TGraphKey, TNodeKey, TEdgeKey> BindVersionIdentity<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphVersionState state
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => MySqlGraphVersions.BindIdentity<TGraphKey, TNodeKey, TEdgeKey>(binding, state);
}
