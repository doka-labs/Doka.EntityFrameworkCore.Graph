namespace Doka.EntityFrameworkCore.Graph;

internal abstract partial class GraphRelationalSetProducer<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    private long? _restrictedOrigins;

    /// <summary>Finds sources that could gain or lose a positive path, including a return to themselves.</summary>
    private async Task PrepareOriginsAsync(
        GraphRelationalSetProducer<TGraphKey, TNodeKey, TEdgeKey> before,
        GraphRelationalSetProducer<TGraphKey, TNodeKey, TEdgeKey> after,
        Action<CancellationToken> validate,
        CancellationToken cancellationToken
    )
    {
        var keys = Columns("K");
        validate(cancellationToken);
        var count = await Tables
            .AppendSelectAsync(
                CurrentAddress,
                keys,
                before.ChangedOrigins(after),
                cancellationToken,
                before.Tables,
                after.Tables)
            .ConfigureAwait(false);

        // WHY: Up to the first changed hop, a witnessing path exists in both graphs. Reverse expansion
        // in the old facts alone therefore covers additions, removals and mixed atomic changes.
        long total = 0;
        while (count != 0)
        {
            validate(cancellationToken);

            // WHY: The old capture owns an empty candidate role. Accumulate each frontier there once.
            // Separate frontier and visited roles avoid reopening the same MySQL temporary table.
            var copied = await before
                .Tables
                .AppendSelectAsync(
                    before.Next,
                    keys,
                    Tables.RelationSql(CurrentAddress),
                    cancellationToken,
                    Tables)
                .ConfigureAwait(false);

            if (copied != count)
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.SessionChanged,
                    "The affected origin population changed during transfer.");
            }

            total = checked(total + count);
            var fresh = await Tables
                .AppendSelectAsync(
                    Next,
                    keys,
                    Predecessors(before),
                    cancellationToken,
                    before.Tables)
                .ConfigureAwait(false);

            await Tables
                .ClearAsync(CurrentAddress, count, cancellationToken)
                .ConfigureAwait(false);

            (CurrentAddress, _next) = (Next, CurrentAddress);
            count = fresh;
        }

        before._restrictedOrigins = total;
    }

    /// <summary>Groups by directed endpoint pair so parallel edges do not invent a reachability change.</summary>
    private string ChangedOrigins(
        GraphRelationalSetProducer<TGraphKey, TNodeKey, TEdgeKey> after
    )
    {
        if (_journalPairs is not null
            && after._journalPairs is not null)
        {
            return JournalOrigins(_journalPairs, after._journalPairs);
        }

        if (_privatePairs
            && after._privatePairs
            && Tables.HasPairLookup(_visited)
            && after.Tables.HasPairLookup(after._visited))
        {
            // WHY: The native joins proved non-null principal keys. Probe the entire opposite pair
            // before deduplicating origins so an unchanged fan-out never enters a grouping table.
            var previous = Tables.ComparisonSql(_visited);
            var current = after.Tables.ComparisonSql(after._visited);

            return $$"""
                SELECT K0 FROM (
                    {{MissingOrigins(previous, current)}}
                    UNION DISTINCT
                    {{MissingOrigins(current, previous)}}
                ) AS dg_changed
                """;
        }

        return GroupedOrigins(Tables.ComparisonSql(_visited), after.Tables.ComparisonSql(after._visited));
    }

    /// <summary>Derives changed directed pairs from the transaction's undo image and live rows.</summary>
    private string JournalOrigins(
        string previous,
        string current
    )
    {
        var origins = Columns("O");
        var keys = Columns("K");
        var selected = string.Join(
            ", ",
            origins.Select((column, index) => $"{Tables.Quote(column)} AS {Tables.Quote(keys[index])}"));

        // WHY: EXCEPT retains the native set domain and cancels all unchanged parallel edges.
        // Compare both directions before projecting origins. A move can affect two different roots.
        // The walks still read canonical principal values from their own side of the change.
        return $$"""
            SELECT {{selected}} FROM ({{previous}} EXCEPT {{current}}) AS dg_journal_removed
            UNION
            SELECT {{selected}} FROM ({{current}} EXCEPT {{previous}}) AS dg_journal_added
            """;
    }

    private string GroupedOrigins(
        string initialPairs,
        string finalPairs
    )
    {
        var origins = Columns("O");
        var keys = Columns("K");
        var pairs = string.Join(
            ", ",
            origins
                .Concat(keys)
                .Select(Tables.Quote));

        var selected = string.Join(
            ", ",
            origins.Select((column, i) =>
                $$"""{{Tables.Quote(column)}} AS {{Tables.Quote(keys[i])}}"""));

        return $$"""
            SELECT DISTINCT {{selected}} FROM (
                SELECT {{pairs}} FROM (
                    SELECT {{pairs}}, 0 AS dg_side FROM ({{initialPairs}}) AS dg_previous
                    UNION ALL
                    SELECT {{pairs}}, 1 AS dg_side FROM ({{finalPairs}}) AS dg_current
                ) AS dg_union GROUP BY {{pairs}} HAVING MIN(dg_side) = MAX(dg_side)
            ) AS dg_changed
            """;
    }

    private static string MissingOrigins(
        string selected,
        string opposite
    ) => $$"""
        SELECT candidate.O0 AS K0 FROM ({{selected}}) AS candidate
        LEFT JOIN ({{opposite}}) AS other ON other.O0 = candidate.O0 AND other.K0 = candidate.K0
        WHERE other.O0 IS NULL
        """;

    private string Predecessors(
        GraphRelationalSetProducer<TGraphKey, TNodeKey, TEdgeKey> before
    )
    {
        var keys = Columns("K");
        var selected = string.Join(
            ", ",
            Columns("O")
                .Select((column, i) =>
                    $$"""dg_edge.{{Tables.Quote(column)}} AS {{Tables.Quote(keys[i])}}"""));

        var unseen = OriginMatch(Columns("O"), keys, "dg_seen");

        return $$"""
            SELECT DISTINCT {{selected}}
            FROM ({{before.Tables.RelationSql(before._visited)}}) AS dg_edge
            JOIN ({{Tables.RelationSql(CurrentAddress)}}) AS dg_origin ON {{OriginMatch(keys, keys)}}
            WHERE NOT EXISTS (
                SELECT 1 FROM ({{before.Tables.RelationSql(before.Next)}}) AS dg_seen WHERE {{unseen}})
            """;
    }
}
