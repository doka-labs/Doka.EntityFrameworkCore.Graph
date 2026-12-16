namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphSetTable
{
    internal string? SplitJournalTable { get; private set; }
    internal MySqlGraphPairProjection? PairProjectionReceipt { get; private set; }
    internal bool NoAdditions { get; private set; }
    internal bool NoRemovals { get; private set; }

    /// <summary>Expands only the predecessors and positive paths affected by actual journal events.</summary>
    internal async Task<string> CaptureJournalAsync(
        MySqlGraphJournalLease journal,
        bool inline,
        CancellationToken cancellationToken
    )
    {
        // WHY: Store the graph coordinate in its actual native domain on published rows.
        // Projecting a string parameter directly could change collation for composed reads.
        var fields = LookupFields(
            journal.Definition.IsMySql
                ? ["O0", "K0"]
                : ["O0", "K0", "G0"]);

        fields.Add("side TINYINT NOT NULL");
        fields.Add("depth BIGINT NOT NULL");
        fields.Add("KEY dg_wave (side, depth)");
        fields.Add("KEY dg_pair (O0, K0, side)");

        var declaration = string.Join(", ", fields);
        var table = await _workspace
            .CreateRoleAsync(_producerRole + "_walk", declaration, cancellationToken)
            .ConfigureAwait(false);

        var sql = new MySqlGraphJournalWalk(
            journal,
            GraphValues()
                .Single(),
            table.Address);

        var parameters = ScopeParameters();
        var affected = 0;
        if (!journal.Definition.IsMySql)
        {
            return await CaptureMariaDbAsync(journal, sql, table.Address, parameters, inline, cancellationToken)
                .ConfigureAwait(false);
        }

        var target = await CreateLookupAsync([["O0", "K0"]], cancellationToken)
            .ConfigureAwait(false);

        await ExecuteExactAsync(sql.Seed, parameters, Record, cancellationToken, compactCommand: true)
            .ConfigureAwait(false);

        if (affected == 0)
        {
            NoAdditions = true;
            NoRemovals = true;

            return target;
        }

        var stage = await _workspace
            .CreateRoleAsync(_producerRole + "_next", declaration, cancellationToken)
            .ConfigureAwait(false);

        await TraverseWavesAsync(sql, table.Address, stage.Address, parameters, cancellationToken)
            .ConfigureAwait(false);

        await AppendSelectAsync(target, ["O0", "K0", "EffectKind"], sql.Difference, cancellationToken)
            .ConfigureAwait(false);

        return target;

        void Record(
            int count
        )
        {
            RetainRoots(count);
            affected = count;
        }
    }

    /// <summary>Writes verified save changes into the private event table and requires an exact, clean count.</summary>
    internal Task ExecuteEventsAsync(
        string sql,
        IReadOnlyList<MySqlGraphParameter>? parameters,
        CancellationToken cancellationToken
    ) => ExecuteExactAsync(sql, [.. ScopeParameters(), .. parameters ?? []], RequireKnownCount, cancellationToken);

    internal Task ExecuteRetiredNodesAsync(
        MySqlGraphJournalLease journal,
        string removed,
        IReadOnlyList<MySqlGraphParameter> parameters,
        CancellationToken cancellationToken
    ) => ExecuteExactAsync(
        journal.RetiredNodesSql(
            GraphValues()
                .Single(),
            removed),
        [.. ScopeParameters(), .. parameters],
        RequireKnownCount,
        cancellationToken);

    private static void RequireKnownCount(
        int count
    )
    {
        if (count < 0)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.QualificationUndetermined,
                "The saved graph changes have no exact row count.");
        }
    }

    private void RetainRoots(
        int count
    )
    {
        if (count < 0)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.QualificationUndetermined,
                "The native journal frontier has no exact row count.");
        }

        Session.Execution.Retain(count);
        _retained = checked(_retained + count);
    }

    private async Task<string> CaptureMariaDbAsync(
        MySqlGraphJournalLease journal,
        MySqlGraphJournalWalk sql,
        string walk,
        List<MySqlGraphParameter> parameters,
        bool inline,
        CancellationToken cancellationToken
    )
    {
        var seed = await journal
            .SeedAsync(MySqlGraphExactSort.Apply(sql.ClassifyAndSeed, mariaDb: true), parameters, cancellationToken)
            .ConfigureAwait(false);

        _context.Validate(cancellationToken);
        RetainRoots(seed.Roots);

        if (seed.Events > MySqlGraphPairProjection.InlineLimit
            && seed.Roots != 0)
        {
            SplitJournalTable = await CreateProjectionAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        var address = SplitJournalTable ?? walk;
        var role = new Role
        {
            CurrentPairs = SplitJournalTable is null
                ? $"""
                SELECT depth AS `Sequence`, G0, O0, K0,
                    side - 3 AS EffectKind, 0 AS `Direct`, 0 AS Kind, 0 AS EffectOperation
                FROM {address} WHERE side IN (3, 4)
                """
                : $"""
                SELECT `Sequence`, G0, O0, K0, EffectKind, 0 AS `Direct`, 0 AS Kind, 0 AS EffectOperation
                FROM {address}
                """,
        };

        _roles.Add(address, role);
        if (seed.Roots == 0)
        {
            NoAdditions = true;
            NoRemovals = true;

            return address;
        }

        var frame = Session.MutationOwner
            ?? throw new InvalidOperationException("The journal requires its mutation owner.");

        journal.Validate(frame);
        var receipt = await MySqlGraphNativeReceipt
                .ReadProjectionAsync(
                    frame,
                    MySqlGraphExactSort.Apply(sql.Traverse(seed, SplitJournalTable, inline), mariaDb: true),
                    parameters,
                    inline,
                    cancellationToken)
                .ConfigureAwait(false)
            ?? throw new InvalidOperationException("The journal projection has no receipt.");

        _context.Validate(cancellationToken);
        AccountProjection(role, receipt.Count);
        NoAdditions = receipt.Count == 0 || receipt.Direction == (int)GraphDirectEdgeChangeKind.Removed;
        NoRemovals = receipt.Count == 0 || receipt.Direction == (int)GraphDirectEdgeChangeKind.Added;
        PairProjectionReceipt = receipt;

        return address;
    }

    // WHY: Large deltas are read by direction and sequence. A separate narrow relation
    // avoids maintaining both wave and visited-pair indexes for every published row.
    private async Task<string> CreateProjectionAsync(
        CancellationToken cancellationToken
    )
    {
        var fields = LookupFields(["G0", "O0", "K0", "EffectKind", "Sequence"]);
        var table = await _workspace
            .CreateRoleAsync(_producerRole + "_delta", string.Join(", ", fields), cancellationToken)
            .ConfigureAwait(false);

        return table.Address;
    }

    // WHY: MySQL prohibits a second reference to a temporary table within the same statement.
    // Keep candidates separate and publish only unseen pairs. Never use INSERT IGNORE: a warning
    // or an unknown row count cannot establish that the frontier is empty.
    private async Task TraverseWavesAsync(
        MySqlGraphJournalWalk sql,
        string walk,
        string stage,
        List<MySqlGraphParameter> parameters,
        CancellationToken cancellationToken
    )
    {
        var subtract = $"""
            DELETE candidate FROM {stage} AS candidate JOIN {walk} AS seen
                ON seen.side = candidate.side AND seen.O0 = candidate.O0 AND seen.K0 = candidate.K0
            """;

        var publish = $"INSERT INTO {walk} (O0, K0, side, depth) SELECT O0, K0, side, depth FROM {stage}";
        var clear = $"DELETE FROM {stage}";

        // WHY: Reuse the same three command texts for every wave. A typed depth parameter
        // avoids rebuilding the first-touch CTE and all joins at each level of a deep graph.
        var depthMapping = Session
                .Context
                .GetService<IRelationalTypeMappingSource>()
                .FindMapping(typeof(long))
            ?? throw new GraphQueryException(
                GraphQueryFailureReason.QualificationUndetermined,
                "The journal requires an integer wave mapping.");

        var reverse = sql.Reverse(stage);
        var initial = sql.Forward(stage, first: true);
        var next = sql.Forward(stage, first: false);
        var count = -1;
        Action<int> record = value => count = value;
        parameters.Add(new MySqlGraphParameter("dg_depth", depthMapping, 0L, false));

        for (var phase = 0; phase < 2; phase++)
        {
            for (long depth = 0;; depth = checked(depth + 1))
            {
                var expand = phase switch
                {
                    0 => reverse,
                    _ when depth == 0 => initial,
                    _ => next,
                };

                parameters[^1] = parameters[^1] with { Value = depth };
                await ExecuteExactAsync(expand, parameters, record, cancellationToken)
                    .ConfigureAwait(false);

                var candidates = RequireCount(count);

                if (candidates == 0)
                {
                    break;
                }

                // WHY: Before the first positive wave, every retained row is an origin marker.
                if (phase == 0
                    || depth != 0)
                {
                    await ExecuteExactAsync(subtract, null, record, cancellationToken)
                        .ConfigureAwait(false);

                    candidates -= RequireCount(count);

                    if (candidates == 0)
                    {
                        break;
                    }
                }

                await ExecuteExactAsync(publish, null, record, cancellationToken)
                    .ConfigureAwait(false);

                RequireCount(count, candidates);
                await ExecuteExactAsync(clear, null, record, cancellationToken)
                    .ConfigureAwait(false);

                RequireCount(count, candidates);
            }
        }

        static int RequireCount(
            int actual,
            int? expected = null
        ) => actual >= 0 && (expected is null || expected == actual)
            ? actual
            : throw new GraphQueryException(
                GraphQueryFailureReason.QualificationUndetermined,
                "The journal transition did not account for every candidate.");
    }
}
