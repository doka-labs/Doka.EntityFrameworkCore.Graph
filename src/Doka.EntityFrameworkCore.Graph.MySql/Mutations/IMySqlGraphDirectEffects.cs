namespace Doka.EntityFrameworkCore.Graph.MySql;

internal interface IMySqlGraphDirectEffects
{
    MySqlGraphMutationScope Scope { get; }

    ValueTask RecordAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphDirectEdgeChange<TGraphKey, TNodeKey, TEdgeKey> change,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull;
}
