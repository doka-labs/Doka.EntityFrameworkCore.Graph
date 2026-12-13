namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphSetTable
{
    /// <summary>Expands only the predecessors and positive paths affected by actual journal events.</summary>
    internal async Task<string> CaptureJournalAsync(
        MySqlGraphJournalLease journal,
        CancellationToken cancellationToken
    )
    {
        var target = await CreateLookupAsync([["O0", "K0"]], cancellationToken).ConfigureAwait(false);
        var fields = LookupFields(["O0", "K0"]);
        fields.Add("side TINYINT NOT NULL");
        fields.Add("depth BIGINT NOT NULL");
        fields.Add("KEY dg_wave (side, depth)");
        fields.Add("KEY dg_pair (O0, K0, side)");

        var table = await _workspace.CreateRoleAsync(
                _producerRole + "_walk", string.Join(", ", fields), cancellationToken)
            .ConfigureAwait(false);

        var sql = new MySqlGraphJournalWalk(journal, GraphValues().Single(), table.Address);
        var parameters = ScopeParameters();
        var affected = 0;
        await ExecuteExactAsync(sql.Seed, parameters, Record, cancellationToken).ConfigureAwait(false);

        if (affected != 0)
        {
            await _context.ExecuteAsync(sql.Traverse, parameters, null, cancellationToken).ConfigureAwait(false);
            _context.Validate(cancellationToken);

            await AppendSelectAsync(target, ["O0", "K0", "EffectKind"], sql.Difference, cancellationToken)
                .ConfigureAwait(false);
        }

        return target;

        void Record(int count)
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
}
