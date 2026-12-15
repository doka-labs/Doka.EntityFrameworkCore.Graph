namespace Doka.Graph.Providers.Tests;

internal sealed class ResultLookupProbe : DbCommandInterceptor
{
    private readonly int _components;
    private readonly bool _installed;
    private readonly ProviderTarget _target;

    public ResultLookupProbe(
        ProviderTarget target,
        int components,
        bool installed
    )
    {
        _target = target;
        _components = components;
        _installed = installed;
    }

    internal bool Enabled { get; set; }
    internal bool ObservedResult { get; private set; }
    internal bool ObservedLookup { get; private set; }
    internal bool ObservedIndexPlan { get; private set; }
    internal bool ObservedReference { get; private set; }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <inheritdoc />
    public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default
    )
    {
        var tablePrefix = _installed
            ? "LookupWorkResult"
            : "dg_";

        if (!Enabled
            || ObservedIndexPlan
            || !command.CommandText.Contains(tablePrefix, StringComparison.Ordinal))
        {
            return result;
        }

        ObservedReference |= command.CommandText.Contains("unindexed reference lookup", StringComparison.Ordinal);
        await using var catalog = command.Connection!.CreateCommand();
        catalog.Transaction = command.Transaction;
        var schema = _installed
            ? "main"
            : "temp";

        catalog.CommandText = CatalogSql(schema, tablePrefix);
        var indexes = new Dictionary<(string Table, string Index), List<string>>();

        await using (var reader = await catalog.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                var table = reader.GetString(0);

                if (!command.CommandText.Contains(table, StringComparison.Ordinal))
                {
                    continue;
                }

                ObservedResult = true;

                if (reader.IsDBNull(1)
                    || reader.IsDBNull(2)
                    || !reader
                        .GetString(1)
                        .StartsWith(
                            _installed
                                ? "DokaLookup_"
                                : "dg_lk_",
                            StringComparison.Ordinal))
                {
                    continue;
                }

                var identity = (table, reader.GetString(1));

                if (!indexes.TryGetValue(identity, out var columns))
                {
                    indexes.Add(identity, columns = []);
                }

                columns.Add(reader.GetString(2));
            }
        }

        ObservedLookup |= indexes.Count != 0;
        var expected = Enumerable
            .Range(0, _components)
            .Select(index => "K" + index)
            .ToArray();

        foreach (var index in indexes.Where(index => _components > 0 && index.Value.SequenceEqual(expected)))
        {
            var table = Quote(index.Key.Table);
            var predicate = string.Join(" AND ", expected.Select(column => $$"""{{Quote(column)}} IS NOT NULL"""));
            await using var explain = command.Connection.CreateCommand();
            explain.Transaction = command.Transaction;
            string? previousSequentialScan = null;

            if (_target.IsPostgres)
            {
                // WHY: This proves eligibility on a deliberately tiny fixture, not a cost-model speed claim.
                explain.CommandText = "SHOW enable_seqscan";
                previousSequentialScan = Convert.ToString(
                    await explain.ExecuteScalarAsync(cancellationToken),
                    CultureInfo.InvariantCulture);

                explain.CommandText = "SET LOCAL enable_seqscan = off";
                await explain.ExecuteNonQueryAsync(cancellationToken);
            }

            try
            {
                explain.CommandText = ExplainSql(table, expected, predicate);

                await using var reader = await explain.ExecuteReaderAsync(cancellationToken);

                while (await reader.ReadAsync(cancellationToken))
                {
                    var plan = reader.GetString(
                        _target.IsSqlite
                            ? 3
                            : 0);

                    ObservedIndexPlan |= plan.Contains(index.Key.Index, StringComparison.Ordinal)
                        && plan.Contains(
                            _target.IsSqlite
                                ? "INDEX"
                                : "Index",
                            StringComparison.Ordinal);
                }
            }
            finally
            {
                if (_target.IsPostgres)
                {
                    explain.CommandText = RestoreSequentialScanSql(previousSequentialScan);

                    await explain.ExecuteNonQueryAsync(cancellationToken);
                }
            }
        }

        return result;
    }

    private string CatalogSql(
        string schema,
        string tablePrefix
    ) => _target.IsSqlite
        ? $$"""
        SELECT t.name, i.name, x.name, x.seqno
        FROM {{schema}}.sqlite_master t
        LEFT JOIN {{schema}}.sqlite_master i ON i.tbl_name = t.name AND i.type = 'index'
        LEFT JOIN pragma_index_info(i.name, '{{schema}}') x ON 1 = 1
        WHERE t.type = 'table' AND t.name LIKE '{{tablePrefix}}%'
        ORDER BY t.name, i.name, x.seqno
        """
        : $$"""
        SELECT t.relname, i.relname, a.attname, k.ordinality - 1
        FROM pg_class t
        LEFT JOIN pg_index ix ON ix.indrelid = t.oid AND ix.indisvalid AND ix.indisready
        LEFT JOIN pg_class i ON i.oid = ix.indexrelid
        LEFT JOIN LATERAL unnest(ix.indkey) WITH ORDINALITY k(attnum, ordinality) ON true
        LEFT JOIN pg_attribute a ON a.attrelid = t.oid AND a.attnum = k.attnum
        WHERE t.relnamespace = {{
            (_installed
                ? "current_schema()::regnamespace"
                : "pg_my_temp_schema()")
        }} AND t.relkind = 'r' AND t.relname LIKE
        '{{tablePrefix}}%'
        ORDER BY t.relname, i.relname, k.ordinality
        """;

    private string ExplainSql(
        string table,
        string[] expected,
        string predicate
    ) => $$"""
        {{
            (_target.IsSqlite
                ? "EXPLAIN QUERY PLAN "
                : "EXPLAIN ")
        }}SELECT {{string.Join(", ", expected.Select(Quote))}}
        FROM {{table}}
        WHERE {{predicate}}
        """;

    private static string RestoreSequentialScanSql(
        string? previousSequentialScan
    ) => $$"""
        SET LOCAL enable_seqscan = {{
            (previousSequentialScan == "off"
                ? "off"
                : "on")
        }}
        """;

    private static string Quote(
        string name
    ) => $$"""
        "{{name.Replace("\"", "\"\"", StringComparison.Ordinal)}}"
        """;
}
