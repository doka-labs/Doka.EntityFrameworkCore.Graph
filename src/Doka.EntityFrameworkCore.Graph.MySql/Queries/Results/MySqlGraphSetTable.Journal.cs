namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphSetTable
{
    /// <summary>Expands only the predecessors and positive paths affected by actual journal events.</summary>
    internal async Task<string> CaptureJournalAsync(
        MySqlGraphJournalLease journal,
        CancellationToken cancellationToken
    )
    {
        var target = await CreateLookupAsync([["O0", "K0"]], cancellationToken)
            .ConfigureAwait(false);

        var fields = LookupFields(["O0", "K0"]);
        fields.Add("side TINYINT NOT NULL");
        fields.Add("depth BIGINT NOT NULL");
        fields.Add("KEY dg_wave (side, depth)");
        fields.Add("KEY dg_pair (O0, K0, side)");

        var declaration = string.Join(", ", fields);
        var table = await _workspace
            .CreateRoleAsync(
                _producerRole + "_walk",
                declaration,
                cancellationToken)
            .ConfigureAwait(false);

        var sql = new MySqlGraphJournalWalk(
            journal,
            GraphValues()
                .Single(),
            table.Address);

        var parameters = ScopeParameters();
        var affected = 0;
        await ExecuteExactAsync(sql.Seed, parameters, Record, cancellationToken, compactCommand: true)
            .ConfigureAwait(false);

        if (affected == 0)
        {
            return target;
        }

        if (!journal.Definition.IsMySql)
        {
            // WHY: MariaDB can reopen the walk inside one compound statement. Read the projection
            // receipt separately because the aggregate affected count includes every wave.
            var role = RequireRole(target);
            string[] columns = ["O0", "K0", "EffectKind"];
            var projection = ProjectionSql(
                target,
                columns,
                sql.Difference,
                role.Sequence,
                PrefixColumns(),
                PrefixValues,
                CompleteColumns(columns));

            var count = await journal
                .ReadCountAsync(sql.Traverse(projection), parameters, cancellationToken)
                .ConfigureAwait(false);

            _context.Validate(cancellationToken);
            AccountProjection(role, count);

            return target;
        }

        var stage = await _workspace
            .CreateRoleAsync(
                _producerRole + "_next",
                declaration,
                cancellationToken)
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
            if (count < 0)
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.QualificationUndetermined,
                    "The native journal frontier has no exact row count.");
            }

            affected = count;
            Session.Execution.Retain(count);
            _retained = checked(_retained + count);
        }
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
