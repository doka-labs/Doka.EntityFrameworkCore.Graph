namespace Doka.EntityFrameworkCore.Graph;

internal abstract partial class GraphRelationalSetProducer<TGraphKey, TNodeKey, TEdgeKey>
{
    /// <summary>Indicates that this owner holds both directions of the exact symmetric difference.</summary>
    internal bool IsPairedDelta { get; private set; }

    /// <summary>Transfers a completed, direction-tagged result into this producer's effect lifetime.</summary>
    protected void PublishPairedDelta(string address)
    {
        _visited = address;
        Tables.Publish();
        IsPairedDelta = true;
    }

    /// <summary>Reads both private snapshots into a single direction-tagged result.</summary>
    private async Task CloseDeltaAsync(
        GraphRelationalSetProducer<TGraphKey, TNodeKey, TEdgeKey> before,
        GraphRelationalSetProducer<TGraphKey, TNodeKey, TEdgeKey> after,
        Action<CancellationToken> validate,
        CancellationToken cancellationToken
    )
    {
        validate(cancellationToken);
        _visited = await Tables.CreateLookupAsync([["O0", "K0"]], cancellationToken).ConfigureAwait(false);
        var previous = before.Tables.RelationSql(before._visited);
        var current = after.Tables.RelationSql(after._visited);

        // WHY: Both walks start at positive first hops. UNION DISTINCT visits each pair once per
        // side, so a singleton group has exactly one owner and retains that side's spelling.
        var projection = $$"""
            WITH RECURSIVE dg_sources (K0) AS (
                {{before.ChangedOrigins(after)}}
                UNION DISTINCT
                SELECT step.O0 FROM dg_sources AS source
                JOIN ({{previous}}) AS step ON step.K0 = source.K0
            ), dg_old (O0, K0) AS (
                {{Walk(previous, "dg_old")}}
            ), dg_new (O0, K0) AS (
                {{Walk(current, "dg_new")}}
            )
            SELECT O0, K0, MIN(dg_side) AS {{Tables.Quote("EffectKind")}} FROM (
                SELECT O0, K0, {{(int)GraphDirectEdgeChangeKind.Removed}} AS dg_side FROM dg_old
                UNION ALL
                SELECT O0, K0, {{(int)GraphDirectEdgeChangeKind.Added}} AS dg_side FROM dg_new
            ) AS dg_pairs GROUP BY O0, K0 HAVING COUNT(*) = 1
            """;

        await Tables.AppendSelectAsync(
                _visited, ["O0", "K0", "EffectKind"], projection, cancellationToken, before.Tables, after.Tables)
            .ConfigureAwait(false);

        validate(cancellationToken);

        static string Walk(string facts, string name) => $$"""
            SELECT step.O0, step.K0 FROM dg_sources AS source
            JOIN ({{facts}}) AS step ON step.O0 = source.K0
            UNION DISTINCT
            SELECT walk.O0, step.K0 FROM {{name}} AS walk
            JOIN ({{facts}}) AS step ON step.O0 = walk.K0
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
        _visited = await Tables.CreateLookupAsync([pairs], cancellationToken).ConfigureAwait(false);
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

            before._restrictedOrigins = await before.Tables.AppendSelectAsync(
                    before._next, ["K0"], origins, cancellationToken, after.Tables)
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

        await Tables.AppendSelectAsync(_visited, pairs, closure, cancellationToken, before.Tables, steps.Tables)
            .ConfigureAwait(false);

        validate(cancellationToken);
    }
}
