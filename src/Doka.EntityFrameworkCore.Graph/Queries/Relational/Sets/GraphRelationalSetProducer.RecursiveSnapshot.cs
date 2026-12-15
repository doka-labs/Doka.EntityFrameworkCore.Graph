namespace Doka.EntityFrameworkCore.Graph;

internal abstract partial class GraphRelationalSetProducer<TGraphKey, TNodeKey, TEdgeKey>
{
    /// <summary>Indicates that this owner holds both directions of the exact symmetric difference.</summary>
    internal bool IsPairedDelta { get; private set; }

    /// <summary>Transfers a completed, direction-tagged result into this producer's effect lifetime.</summary>
    protected void PublishPairedDelta(
        string address
    )
    {
        _visited = address;
        Tables.Publish();
        IsPairedDelta = true;
    }

    /// <summary>Reads both snapshots into a single direction-tagged result.</summary>
    private async Task CloseDeltaAsync(
        GraphRelationalSetProducer<TGraphKey, TNodeKey, TEdgeKey> before,
        GraphRelationalSetProducer<TGraphKey, TNodeKey, TEdgeKey> after,
        Action<CancellationToken> validate,
        CancellationToken cancellationToken
    )
    {
        validate(cancellationToken);
        var origins = Columns("O");
        var keys = Columns("K");
        string[] pairs = [.. origins, .. keys];
        _visited = await Tables
            .CreateLookupAsync([pairs], cancellationToken)
            .ConfigureAwait(false);

        var projection = DeltaProjection(before, after, origins, keys, pairs);

        await Tables
            .AppendSelectAsync(
                _visited,
                [.. pairs, "EffectKind"],
                projection,
                cancellationToken,
                before.Tables,
                after.Tables)
            .ConfigureAwait(false);

        validate(cancellationToken);
    }

    /// <summary>Builds the walk over both snapshots that keeps each pair present on exactly one side.</summary>
    private string DeltaProjection(
        GraphRelationalSetProducer<TGraphKey, TNodeKey, TEdgeKey> before,
        GraphRelationalSetProducer<TGraphKey, TNodeKey, TEdgeKey> after,
        string[] origins,
        string[] keys,
        string[] pairs
    )
    {
        var previous = before.Tables.RelationSql(before._visited);
        var current = after.Tables.RelationSql(after._visited);
        var pairNames = string.Join(", ", pairs.Select(Tables.Quote));
        var pairDefinitions = string.Empty;
        string changes;

        if (before.Tables is GraphRelationalSetTable { MaterializePairs: true }
            && after.Tables is GraphRelationalSetTable { MaterializePairs: true })
        {
            // WHY: Build each canonical pair set once. SQLite can index both directions
            // independently, including reverse walks over images with only a forward key.
            pairDefinitions = $$"""
                dg_before_pairs AS MATERIALIZED ({{previous}}),
                dg_after_pairs AS MATERIALIZED ({{current}}),
                """;

            previous = $"SELECT {pairNames} FROM dg_before_pairs";
            current = $"SELECT {pairNames} FROM dg_after_pairs";
            changes = before._journalPairs is not null && after._journalPairs is not null
                ? before.JournalOrigins(before._journalPairs, after._journalPairs)
                : before.GroupedOrigins(previous, current);
        }
        else
        {
            changes = before.ChangedOrigins(after);
        }

        var originValues = Qualified("dg_edge", origins);
        var destinations = Qualified("dg_edge", keys);
        var starts = Qualified("dg_origin", origins);

        // WHY: Both private captures prove non-null keys. Ordinary equality propagates
        // both traversal directions through the canonical joins to the original indexes.
        var nonNull = before._privatePairs && after._privatePairs;
        var forward = OriginMatch(origins, keys, nonNull: nonNull);
        var reverse = OriginMatch(keys, keys, nonNull: nonNull);
        var reverseJoin = before.Tables.SnapshotJoin(before._visited, reverse: true);

        // WHY: Both walks start at positive first hops. UNION visits each pair once per side,
        // so a singleton group has exactly one owner and retains that side's spelling.
        return $$"""
            WITH RECURSIVE {{pairDefinitions}}dg_sources ({{string.Join(", ", keys.Select(Tables.Quote))}}) AS (
                {{changes}}
                UNION
                SELECT {{originValues}} FROM dg_sources AS dg_origin
                {{reverseJoin}} ({{previous}}) AS dg_edge ON {{reverse}}
            ), dg_old ({{pairNames}}) AS (
                {{Walk(previous, "dg_old", before.Tables.SnapshotJoin(before._visited))}}
            ), dg_new ({{pairNames}}) AS (
                {{Walk(current, "dg_new", after.Tables.SnapshotJoin(after._visited))}}
            )
            SELECT {{pairNames}}, MIN(dg_side) AS {{Tables.Quote("EffectKind")}} FROM (
                SELECT {{pairNames}}, {{(int)GraphDirectEdgeChangeKind.Removed}} AS dg_side FROM dg_old
                UNION ALL
                SELECT {{pairNames}}, {{(int)GraphDirectEdgeChangeKind.Added}} AS dg_side FROM dg_new
            ) AS dg_pairs GROUP BY {{pairNames}} HAVING COUNT(*) = 1
            """;

        string Qualified(
            string alias,
            string[] columns
        ) => string.Join(", ", columns.Select(column => $"{alias}.{Tables.Quote(column)}"));

        string Walk(
            string facts,
            string name,
            string join
        ) => $$"""
            SELECT {{originValues}}, {{destinations}} FROM dg_sources AS dg_origin
            {{join}} ({{facts}}) AS dg_edge ON {{forward}}
            UNION
            SELECT {{starts}}, {{destinations}} FROM {{name}} AS dg_origin
            {{join}} ({{facts}}) AS dg_edge ON {{forward}}
            """;
    }

    /// <summary>Computes a complete positive closure directly into the published pair role.</summary>
    private async Task CloseSnapshotAsync(
        GraphRelationalSetProducer<TGraphKey, TNodeKey, TEdgeKey> before,
        GraphRelationalSetProducer<TGraphKey, TNodeKey, TEdgeKey> steps,
        GraphRelationalSetProducer<TGraphKey, TNodeKey, TEdgeKey>? after,
        Action<CancellationToken> validate,
        CancellationToken cancellationToken
    )
    {
        validate(cancellationToken);
        string[] pairs = ["O0", "K0"];
        _visited = await Tables
            .CreateLookupAsync([pairs], cancellationToken)
            .ConfigureAwait(false);

        var facts = steps.Tables.RelationSql(steps._visited);

        if (after is not null)
        {
            // WHY: The first reconstruction scans the old facts. Keep its reverse closure on the old
            // owner so the second reconstruction can reuse it even if it needs the iterative plan.
            var origins = $$"""
                WITH RECURSIVE dg_sources (K0) AS (
                    {{before.ChangedOrigins(after)}}
                    UNION DISTINCT
                    SELECT step.O0 FROM dg_sources AS source
                    JOIN ({{facts}}) AS step ON step.K0 = source.K0
                )
                SELECT K0 FROM dg_sources
                """;

            before._restrictedOrigins = await before
                .Tables
                .AppendSelectAsync(before.Next, ["K0"], origins, cancellationToken, after.Tables)
                .ConfigureAwait(false);

            validate(cancellationToken);
        }

        if (before._restrictedOrigins is 0)
        {
            return;
        }

        // WHY: Only positive first hops seed the walk. Deduplicating complete pairs terminates
        // cycles without dropping a genuine return to the source or adding a zero-length pair.
        var closure = $$"""
            WITH RECURSIVE dg_snapshot (O0, K0) AS (
                {{before.FirstHops(steps, pairs)}}
                UNION DISTINCT
                SELECT walk.O0, step.K0 FROM dg_snapshot AS walk
                JOIN ({{facts}}) AS step ON step.O0 = walk.K0
            )
            SELECT O0, K0 FROM dg_snapshot
            """;

        await Tables
            .AppendSelectAsync(_visited, pairs, closure, cancellationToken, before.Tables, steps.Tables)
            .ConfigureAwait(false);

        validate(cancellationToken);
    }
}
