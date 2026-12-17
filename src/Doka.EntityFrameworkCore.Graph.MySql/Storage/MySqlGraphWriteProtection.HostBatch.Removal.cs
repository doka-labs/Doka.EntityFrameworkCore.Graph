namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphWriteProtection
{
    internal sealed partial class HostBatch
    {
        private const int RemovalPage = EndpointLimit / 2;

        /// <summary>Locks every edge that the save removes and reads the stored spelling of its endpoints.</summary>
        /// <returns><see langword="false" /> if a row or a principal is missing, which needs the point reads.</returns>
        internal async Task<bool> CaptureRemovalsAsync(
            GraphHostMutationPlan plan,
            (string Source, string Target)[] pairs,
            CancellationToken cancellationToken
        )
        {
            for (var start = 0; start < pairs.Length; start += RemovalPage)
            {
                _owner.Validate();
                var end = Math.Min(pairs.Length, start + RemovalPage);
                var (rows, parameters) = await RemovedRowsAsync(plan, start, end, cancellationToken)
                    .ConfigureAwait(false);

                var sql = $$"""
                    SELECT q.i, {{_left}}, {{_right}} FROM {{rows}}
                    LEFT {{_removedJoin}}
                    {{_leftJoin}}
                    {{_rightJoin}}
                    ORDER BY q.i FOR UPDATE
                    """;

                if (!await VerifyPageAsync(
                        sql,
                        parameters,
                        pairs,
                        start,
                        end,
                        false,
                        cancellationToken)
                    .ConfigureAwait(false))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>Requires that the completed save left none of the removed edges in the table.</summary>
        internal async Task VerifyRemovalsAsync(
            GraphHostMutationPlan plan,
            CancellationToken cancellationToken
        )
        {
            for (var start = 0; start < RemovedCount; start += RemovalPage)
            {
                var end = Math.Min(RemovedCount, start + RemovalPage);
                var (rows, parameters) = await RemovedRowsAsync(plan, start, end, cancellationToken)
                    .ConfigureAwait(false);

                await ProtectPageAsync(
                        $"SELECT q.i FROM {rows} {_removedJoin} FOR UPDATE",
                        parameters,
                        cancellationToken,
                        requireEmpty: true)
                    .ConfigureAwait(false);
            }
        }

        private async Task<(string Rows, List<MySqlGraphParameter> Parameters)> RemovedRowsAsync(
            GraphHostMutationPlan plan,
            int start,
            int end,
            CancellationToken cancellationToken
        )
        {
            var facts = await _owner
                .Frame
                .GetRuntimeFactsAsync(cancellationToken)
                .ConfigureAwait(false);

            var parameters = new List<MySqlGraphParameter>(1 + 2 * (end - start))
            {
                new("graph", _edgeGraph.GetRelationalTypeMapping(), _graph, false),
            };

            // WHY: MySQL requires a ROW constructor for each tuple; MariaDB expects the tuple itself.
            var open = facts.IsMariaDb
                ? "("
                : "ROW(";

            var values = new StringBuilder();

            for (var index = start; index < end; index++)
            {
                var entry = plan.Entries[_removedOrdinals[index]];
                var slot = (index - start).ToString(CultureInfo.InvariantCulture);
                parameters.Add(
                    new MySqlGraphParameter(
                        "a" + slot,
                        _from.GetRelationalTypeMapping(),
                        entry.Value(_from, original: true),
                        false));

                parameters.Add(
                    new MySqlGraphParameter(
                        "b" + slot,
                        _to.GetRelationalTypeMapping(),
                        entry.Value(_to, original: true),
                        false));

                var separator = index == start
                    ? string.Empty
                    : ", ";

                values.Append(
                    CultureInfo.InvariantCulture,
                    $$"""
                    {{separator}}{{open}}{{slot}}, CONVERT(@a{{slot}} USING utf8mb4) COLLATE {{_collation}},
                    CONVERT(@b{{slot}} USING utf8mb4) COLLATE {{_collation}})
                    """);
            }

            return ($"(WITH coords(i, a, b) AS (VALUES {values}) SELECT * FROM coords) AS q", parameters);
        }
    }
}
