namespace Doka.EntityFrameworkCore.Graph;

internal abstract partial class GraphRelationalSetProducer<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    /// <summary>Returns the selected pairs absent from the other view under native key equality.</summary>
    internal IQueryable<Dictionary<string, object>> ExceptPairs(
        GraphRelationalSetProducer<TGraphKey, TNodeKey, TEdgeKey> other
    )
    {
        // WHY: EF null compensation can reduce a composite lookup to its origin prefix. Keep the
        // provider's null-safe operator on both coordinates, without changing user predicate semantics.
        var predicate = string.Join(
            " AND ",
            OutputIdentity()
                .Select(column => Tables.Match(
                    $$"""chosen.{{Tables.Quote(column)}}""",
                    $$"""opposite.{{Tables.Quote(column)}}""")));

        return Tables.RootSql(
            $$"""
            SELECT chosen.* FROM ({{Tables.RelationSql(_visited)}}) AS chosen
            WHERE NOT EXISTS (
                SELECT 1 FROM ({{other.Tables.RelationSql(other._visited)}}) AS opposite
                WHERE {{predicate}})
            """,
            other.Tables);
    }
}
