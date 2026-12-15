namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Tests temporary finite domains without source grants or transaction-ending ALTER.</summary>
public sealed partial class GraphNativeTemporaryDomainAlternativeTests
{
    private readonly GraphDatabaseFixture _fixture;
    private readonly ITestOutputHelper _output;

    public GraphNativeTemporaryDomainAlternativeTests(
        GraphDatabaseFixture fixture,
        ITestOutputHelper output
    )
    {
        _fixture = fixture;
        _output = output;
    }

    /// <summary>Uses both literal modes on every actual selected server profile.</summary>
    public static TheoryData<string, bool> LiteralModes
    {
        get
        {
            var cases = new TheoryData<string, bool>();
            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, false);
                cases.Add(target.Alias, true);
            }

            return cases;
        }
    }

    private static async Task ObserveCursorFiniteAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        string table,
        string column,
        int count,
        bool set,
        List<string> values,
        bool maria,
        CancellationToken cancellationToken
    )
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $$"""
            BEGIN NOT ATOMIC DECLARE c CURSOR FOR
            SELECT `{{column}}` AS x
            FROM `{{table}}`; BEGIN DECLARE v ROW TYPE OF c; DECLARE n INT UNSIGNED DEFAULT 1; WHILE n <=
            {{count.ToString(CultureInfo.InvariantCulture)}} DO SET v.x={{(set
                ? "CAST(1 AS UNSIGNED) << (n-1)"
                : "n")}};
            SELECT n,CAST(v.x ^ 0 AS UNSIGNED),HEX(CONVERT(v.x USING utf8mb4)),CHARSET(v.x),COLLATION(v.x); SET
            n=n+1; END WHILE; END;
            SELECT @@in_transaction,CONNECTION_ID(); END
            """;

        if (!maria)
        {
            // WHY: Anonymous cursor/ROW TYPE OF blocks are MariaDB grammar. MySQL must reject
            // that recipe and qualify its own inherited finite column through native CTAS instead.
            var unsupported = await Record.ExceptionAsync(async () =>
            {
                await using var rejected = await command.ExecuteReaderAsync(cancellationToken);
            });

            Assert.Equal(
                1064,
                Assert.IsType<MySqlException>(unsupported)
                    .Number);

            await ObserveProjectedFiniteAsync(
                connection,
                transaction,
                table,
                column,
                count,
                set,
                values,
                cancellationToken);

            return;
        }

        await using var native = Assert.IsType<MySqlDataReader>(await command.ExecuteReaderAsync(cancellationToken));
        for (var index = 0; index < count; index++)
        {
            Assert.Equal(5, native.FieldCount);
            Assert.True(await native.ReadAsync(cancellationToken));
            Assert.Equal(index + 1, native.GetInt32(0));
            Assert.Equal(
                set
                    ? 1UL << index
                    : (ulong)(index + 1),
                native.GetUInt64(1));

            values.Add(new UTF8Encoding(false, true).GetString(Convert.FromHexString(native.GetString(2))));
            Assert.Equal("utf8mb4", native.GetString(3));
            Assert.Equal("utf8mb4_bin", native.GetString(4));
            Assert.False(await native.ReadAsync(cancellationToken));
            Assert.True(await native.NextResultAsync(cancellationToken));
        }

        Assert.Equal(2, native.FieldCount);
        Assert.True(await native.ReadAsync(cancellationToken));
        Assert.True(native.GetBoolean(0));
        Assert.Equal(connection.ServerThread, native.GetInt64(1));
        Assert.False(await native.ReadAsync(cancellationToken));
        while (await native.NextResultAsync(cancellationToken))
        {
            Assert.Equal(0, native.FieldCount);
            Assert.False(await native.ReadAsync(cancellationToken));
        }
    }

    private static async Task ObserveProjectedFiniteAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        string table,
        string column,
        int count,
        bool set,
        List<string> values,
        CancellationToken cancellationToken
    )
    {
        const string copied = "`ProjectedFinite`";
        await ExecuteAsync(
            connection,
            $$"""
            CREATE TEMPORARY TABLE {{copied}} ENGINE=InnoDB AS
            SELECT CAST(0 AS UNSIGNED) AS `n`,`{{column}}` AS `v`
            FROM `{{table}}` LIMIT 0
            """,
            cancellationToken,
            transaction);

        try
        {
            var insert = ProjectedFiniteInsert(copied, count, set);
            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = insert;
            Assert.Equal(count, await command.ExecuteNonQueryAsync(cancellationToken));
            command.CommandText = $$"""
                SELECT `n`,CAST(`v` ^ 0 AS UNSIGNED),HEX(CONVERT(`v` USING utf8mb4)),CHARSET(`v`),COLLATION(`v`)
                FROM {{copied}}
                ORDER BY `n`
                """;

            await using (var native = Assert.IsType<MySqlDataReader>(
                await command.ExecuteReaderAsync(cancellationToken)))
            {
                Assert.Equal(5, native.FieldCount);

                for (var index = 0; index < count; index++)
                {
                    Assert.True(await native.ReadAsync(cancellationToken));
                    Assert.Equal(index + 1, native.GetInt32(0));
                    Assert.Equal(
                        set
                            ? 1UL << index
                            : (ulong)(index + 1),
                        native.GetUInt64(1));

                    values.Add(new UTF8Encoding(false, true).GetString(Convert.FromHexString(native.GetString(2))));
                    Assert.Equal("utf8mb4", native.GetString(3));
                    Assert.Equal("utf8mb4_bin", native.GetString(4));
                }

                Assert.False(await native.ReadAsync(cancellationToken));
                Assert.False(await native.NextResultAsync(cancellationToken));
            }

            Assert.True(
                await MySqlTestSessionFacts.ReadTransactionActiveAsync(connection, transaction, cancellationToken));

            command.CommandText = "SELECT CONNECTION_ID()";
            await using var state = Assert.IsType<MySqlDataReader>(await command.ExecuteReaderAsync(cancellationToken));
            Assert.True(await state.ReadAsync(cancellationToken));
            Assert.Equal(connection.ServerThread, state.GetInt64(0));
            Assert.False(await state.ReadAsync(cancellationToken));
            Assert.False(await state.NextResultAsync(cancellationToken));
        }
        finally
        {
            await ExecuteAsync(
                connection,
                $$"""
                DROP TEMPORARY TABLE {{copied}}
                """,
                CancellationToken.None,
                transaction);
        }
    }

    private static string ProjectedFiniteInsert(
        string copied,
        int count,
        bool set
    )
    {
        var insert = new StringBuilder("INSERT INTO ")
            .Append(copied)
            .Append(" (`n`,`v`) VALUES ");

        for (var index = 0; index < count; index++)
        {
            if (index != 0)
            {
                insert.Append(',');
            }

            insert
                .Append('(')
                .Append((index + 1).ToString(CultureInfo.InvariantCulture))
                .Append(',')
                .Append(
                    (set
                        ? 1UL << index
                        : (ulong)(index + 1)).ToString(CultureInfo.InvariantCulture))
                .Append(')');
        }

        return insert.ToString();
    }

    private static string HexLiteral(
        string value
    ) => $$"""X'{{Convert.ToHexString(new UTF8Encoding(false, true).GetBytes(value))}}'""";

    private static string Literal(
        string value,
        bool noBackslashEscapes
    ) => $$"""
        '{{(noBackslashEscapes
                ? value
                : value.Replace("\\", "\\\\", StringComparison.Ordinal))
            .Replace("'", "''", StringComparison.Ordinal)}}'
        """;

    private static Task SetModeAsync(
        MySqlConnection connection,
        bool noBackslashEscapes,
        CancellationToken cancellationToken
    ) => ExecuteAsync(
        connection,
        $$"""
        SET SESSION sql_mode='STRICT_ALL_TABLES,NO_ENGINE_SUBSTITUTION{{(noBackslashEscapes
            ? ",NO_BACKSLASH_ESCAPES'"
            : "'")}}
        """,
        cancellationToken);

    private static async Task ExecuteAsync(
        MySqlConnection connection,
        string sql,
        CancellationToken cancellationToken,
        MySqlTransaction? transaction = null
    )
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
