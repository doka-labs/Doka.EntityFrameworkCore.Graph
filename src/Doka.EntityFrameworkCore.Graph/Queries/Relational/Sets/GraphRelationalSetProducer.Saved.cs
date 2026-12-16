namespace Doka.EntityFrameworkCore.Graph;

internal abstract partial class GraphRelationalSetProducer<TGraphKey, TNodeKey, TEdgeKey>
{
    /// <summary>Derives both directions of the delta from the verified edge changes of one completed save.</summary>
    /// <param name="changes">The owner of the recorded edge changes.</param>
    /// <param name="address">The role that holds the recorded edge changes.</param>
    /// <param name="validate">Validates the native session between two statements.</param>
    /// <param name="cancellationToken">Cancels forward work.</param>
    protected async Task InitializeSavedAsync(
        GraphRelationalSetStorage changes,
        string address,
        Action<CancellationToken> validate,
        CancellationToken cancellationToken
    )
    {
        validate(cancellationToken);
        string[] pairs = [.. Columns("O"), .. Columns("K")];
        string[] columns = [.. pairs, "EffectKind"];
        var recursive = ((GraphRelationalSetTable)Tables).SupportsRecursiveClosure;
        var paths = new GraphRelationalSavedPaths(
            Tables,
            Identity.Nodes[0],
            EdgeSources[0],
            ((GraphRelationalSetTable)Tables).BorrowedPairJoin);

        var recorded = changes.RelationSql(address);
        var changed = await Tables
            .CreateLookupAsync([pairs], cancellationToken)
            .ConfigureAwait(false);

        var count = await Tables
            .AppendSelectAsync(changed, columns, paths.ChangedPairs(recorded), cancellationToken, changes)
            .ConfigureAwait(false);

        _visited = await Tables
            .CreateLookupAsync([pairs], cancellationToken)
            .ConfigureAwait(false);

        if (count != 0)
        {
            var membership = Tables.RelationSql(changed);
            var walks = recursive
                ? paths.Walks(membership, ((GraphRelationalSetTable)Tables).SupportsLateralJoin)
                : await WalkSavedAsync(paths, changed, validate, cancellationToken)
                    .ConfigureAwait(false);

            await Tables
                .AppendSelectAsync(_visited, columns, paths.Difference(walks, recorded), cancellationToken, changes)
                .ConfigureAwait(false);

            await RequireStoredKeysAsync(pairs, cancellationToken)
                .ConfigureAwait(false);
        }

        validate(cancellationToken);
        PublishPairedDelta(_visited);
    }

    /// <summary>Walks both sides in waves where the engine cannot eliminate duplicates inside a recursion.</summary>
    private async Task<string> WalkSavedAsync(
        GraphRelationalSavedPaths paths,
        string changed,
        Action<CancellationToken> validate,
        CancellationToken cancellationToken
    )
    {
        var origins = Columns("O");
        var keys = Columns("K");
        string[] pairs = [.. origins, .. keys];
        string[] depthColumns = [.. keys, "EffectOperation"];
        string[] walkColumns = [.. pairs, "EffectKind", "EffectOperation"];
        var sources = await Tables
            .CreateLookupAsync([keys], cancellationToken)
            .ConfigureAwait(false);

        var walks = await Tables
            .CreateLookupAsync([pairs], cancellationToken)
            .ConfigureAwait(false);

        var known = Tables.RelationSql(sources);
        var starts = string.Join(
            ", ",
            origins.Select((origin, index) => $"{Tables.Quote(origin)} AS {Tables.Quote(keys[index])}"));

        var wave = await Tables
            .AppendSelectAsync(
                sources,
                depthColumns,
                AtDepth($"SELECT DISTINCT {starts} FROM ({Tables.RelationSql(changed)}) AS c", 0),
                cancellationToken)
            .ConfigureAwait(false);

        for (long depth = 0; wave != 0; depth++)
        {
            validate(cancellationToken);
            wave = await Tables
                .AppendSelectAsync(
                    sources,
                    depthColumns,
                    AtDepth(paths.Predecessors(Wave(known, depth), known), depth + 1),
                    cancellationToken)
                .ConfigureAwait(false);
        }

        // WHY: Both sides start at separate zero-length rows that are not visits. A positive return to an origin is
        // therefore never discarded as an already visited pair.
        var kind = Tables.Quote("EffectKind");
        var repeated = string.Join(
            ", ",
            keys
                .Select((key, index) => $"{Tables.Quote(key)} AS {Tables.Quote(origins[index])}")
                .Concat(keys.Select(Tables.Quote)));

        var first = $"""
            SELECT {repeated}, {(int)GraphDirectEdgeChangeKind.Removed} AS {kind} FROM ({known}) AS dg_before
            UNION ALL
            SELECT {repeated}, {(int)GraphDirectEdgeChangeKind.Added} AS {kind} FROM ({known}) AS dg_after
            """;

        var membership = Tables.RelationSql(changed);
        var visited = Tables.RelationSql(walks);
        wave = await Tables
            .AppendSelectAsync(
                walks,
                walkColumns,
                AtDepth(paths.Successors(first, membership, null), 1),
                cancellationToken)
            .ConfigureAwait(false);

        for (long depth = 1; wave != 0; depth++)
        {
            validate(cancellationToken);
            wave = await Tables
                .AppendSelectAsync(
                    walks,
                    walkColumns,
                    AtDepth(paths.Successors(Wave(visited, depth), membership, visited), depth + 1),
                    cancellationToken)
                .ConfigureAwait(false);
        }

        return visited;

        string AtDepth(
            string projection,
            long depth
        ) => $$"""
            SELECT dg_wave.*, {{depth.ToString(CultureInfo.InvariantCulture)}} AS {{Tables.Quote("EffectOperation")}}
            FROM ({{projection}}) AS dg_wave
            """;

        string Wave(
            string relation,
            long depth
        ) => $$"""
            SELECT * FROM ({{relation}}) AS dg_visited
            WHERE {{Tables.Quote("EffectOperation")}} = {{depth.ToString(CultureInfo.InvariantCulture)}}
            """;
    }

    /// <summary>Rejects a path over an edge whose endpoint has no node row.</summary>
    private async Task RequireStoredKeysAsync(
        string[] pairs,
        CancellationToken cancellationToken
    )
    {
        var missing = string.Join(" OR ", pairs.Select(column => $"dg_pair.{Tables.Quote(column)} IS NULL"));
        if (await Tables
            .RootSql($"SELECT * FROM ({Tables.RelationSql(_visited)}) AS dg_pair WHERE {missing}")
            .AnyAsync(cancellationToken)
            .ConfigureAwait(false))
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.EndpointIntegrityViolation,
                "An original edge has no participating scoped endpoint.");
        }
    }
}
