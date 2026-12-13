namespace Doka.EntityFrameworkCore.Graph;

internal abstract partial class GraphRelationalSetProducer<TGraphKey, TNodeKey, TEdgeKey>
{
    /// <summary>Closes only changed origins from positive one-hop witnesses in the selected snapshot.</summary>
    private async Task ExpandOriginsAsync(
        GraphRelationalSetProducer<TGraphKey, TNodeKey, TEdgeKey> before,
        GraphRelationalSetProducer<TGraphKey, TNodeKey, TEdgeKey> steps,
        string[] pairs,
        Action<CancellationToken> validate,
        CancellationToken cancellationToken
    )
    {
        if (before._restrictedOrigins is 0)
        {
            return;
        }

        // WHY: Starting at length one preserves positive self pairs. A source with no outgoing step
        // cannot contribute even when its node disappeared or its last incoming edge changed.
        var projection = before.FirstHops(steps, pairs);
        var count = await Tables
            .AppendSelectAsync(
                CurrentAddress,
                pairs,
                projection,
                cancellationToken,
                before.Tables,
                steps.Tables)
            .ConfigureAwait(false);

        while (count != 0)
        {
            validate(cancellationToken);
            await Tables
                .CopyAsync(CurrentAddress, _visited, pairs, count, cancellationToken)
                .ConfigureAwait(false);

            var fresh = await Tables
                .AppendSelectAsync(
                    Next,
                    pairs,
                    NextHops(steps, pairs),
                    cancellationToken,
                    steps.Tables)
                .ConfigureAwait(false);

            await Tables
                .ClearAsync(CurrentAddress, count, cancellationToken)
                .ConfigureAwait(false);

            (CurrentAddress, _next) = (Next, CurrentAddress);
            count = fresh;
        }
    }

    private string FirstHops(
        GraphRelationalSetProducer<TGraphKey, TNodeKey, TEdgeKey> steps,
        string[] pairs
    )
    {
        var conditions = _restrictedOrigins is null
            ? ""
            : $$"""
            WHERE EXISTS (
                SELECT 1 FROM ({{Tables.RelationSql(Next)}}) AS dg_origin
                WHERE {{OriginMatch(Columns("O"), Columns("K"))}})
            """;

        return $$"""
            SELECT DISTINCT {{string.Join(", ", pairs.Select(Tables.Quote))}}
            FROM ({{steps.Tables.RelationSql(steps._visited)}}) AS dg_edge
            {{conditions}}
            """;
    }

    private string NextHops(
        GraphRelationalSetProducer<TGraphKey, TNodeKey, TEdgeKey> steps,
        string[] pairs
    )
    {
        var origins = Columns("O");
        var keys = Columns("K");
        var projection = origins
            .Select(name => $"dg_origin.{Tables.Quote(name)}")
            .Concat(keys.Select(name => $"dg_edge.{Tables.Quote(name)}"))
            .ToArray();

        var known = string.Join(
            " AND ",
            pairs.Select((name, i) =>
                Tables.Match($"dg_seen.{Tables.Quote(name)}", projection[i])));

        return $$"""
            SELECT DISTINCT {{string.Join(", ", projection)}}
            FROM ({{Tables.RelationSql(CurrentAddress)}}) AS dg_origin
            JOIN ({{steps.Tables.RelationSql(steps._visited)}}) AS dg_edge
                ON {{OriginMatch(origins, keys)}}
            WHERE NOT EXISTS (SELECT 1 FROM ({{Tables.RelationSql(_visited)}}) AS dg_seen WHERE {{known}})
            """;
    }

    private string OriginMatch(
        string[] edge,
        string[] origin,
        string alias = "dg_origin",
        bool nonNull = false
    ) => string.Join(
        " AND ",
        edge.Select((key, i) =>
        {
            var left = $"dg_edge.{Tables.Quote(key)}";
            var right = $"{alias}.{Tables.Quote(origin[i])}";

            return nonNull
                ? $"{left} = {right}"
                : Tables.Match(left, right);
        }));
}
