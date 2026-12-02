namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Qualifies original temporary metadata before it can become a copied-domain witness.</summary>
public sealed partial class GraphNativeTemporaryDomainTests
{
    private readonly GraphDatabaseFixture _fixture;
    private readonly ITestOutputHelper _output;

    public GraphNativeTemporaryDomainTests(
        GraphDatabaseFixture fixture,
        ITestOutputHelper output
    )
    {
        _fixture = fixture;
        _output = output;
    }

    /// <summary>Exercises both native literal modes without adding privileges on business tables.</summary>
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

    private static async Task ObserveFiniteAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        string column,
        int count,
        bool set,
        List<string> values,
        CancellationToken cancellationToken
    )
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $$"""
            BEGIN NOT ATOMIC DECLARE v TYPE OF `Finite`.`{{column}}`; DECLARE n INT UNSIGNED DEFAULT 1; WHILE n
            <= {{count.ToString(CultureInfo.InvariantCulture)}} DO SET v = {{(set
                ? "CAST(1 AS UNSIGNED) << (n-1)"
                : "n")}};
            SELECT n,CAST(v ^ 0 AS UNSIGNED),HEX(CONVERT(v USING utf8mb4)),CHARSET(v),COLLATION(v); SET n=n+1;
            END WHILE;
            SELECT @@in_transaction,CONNECTION_ID(); END
            """;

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

    private static void AssertIndex(
        IReadOnlyList<IndexRow> rows,
        string name,
        bool unique,
        string[] columns,
        bool maria
    )
    {
        var selected = rows
            .Where(row => row.Name == name)
            .OrderBy(row => row.Position)
            .ToArray();

        Assert.Equal(columns, selected.Select(row => row.Column));
        Assert.Equal(Enumerable.Range(1, columns.Length), selected.Select(row => row.Position));
        Assert.All(
            selected,
            row =>
            {
                Assert.Equal(unique, row.Unique);
                Assert.True(row.Full);
                Assert.Equal("A", row.Direction);
                Assert.Equal("BTREE", row.Type);
                Assert.Equal(
                    maria
                        ? "NO"
                        : "YES",
                    row.Availability);
            });
    }

    private static void AssertHeader(
        MySqlDataReader native,
        string[] names
    )
    {
        Assert.Equal(names.Length, native.FieldCount);
        for (var index = 0; index < names.Length; index++)
        {
            Assert.Equal(names[index], native.GetName(index));
        }
    }

    private static string? Text(
        MySqlDataReader native,
        int ordinal
    ) => native.IsDBNull(ordinal)
        ? null
        : native.GetString(ordinal);

    private static async Task<ColumnRow> OneColumnAsync(
        MySqlConnection connection,
        string table,
        CancellationToken cancellationToken,
        MySqlTransaction? transaction = null
    )
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $$"""SHOW FULL COLUMNS FROM `{{table}}`""";
        await using var native = Assert.IsType<MySqlDataReader>(await command.ExecuteReaderAsync(cancellationToken));
        Assert.True(await native.ReadAsync(cancellationToken));
        var result = new ColumnRow(
            native.GetString(0),
            native.GetString(1),
            Text(native, 2),
            native.GetString(3),
            Text(native, 5),
            Text(native, 6));

        Assert.False(await native.ReadAsync(cancellationToken));
        Assert.False(await native.NextResultAsync(cancellationToken));

        return result;
    }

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

    private static string Literal(
        string value,
        bool noBackslashEscapes
    ) => $$"""
        '{{(noBackslashEscapes
                ? value
                : value.Replace("\\", "\\\\", StringComparison.Ordinal))
            .Replace("'", "''", StringComparison.Ordinal)}}'
        """;

    private static async Task RequireTransactionAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        CancellationToken cancellationToken,
        bool expectedActive = true
    )
    {
        Assert.Equal(
            expectedActive,
            await MySqlTestSessionFacts.ReadTransactionActiveAsync(
                connection,
                transaction,
                cancellationToken));

        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT CONNECTION_ID()";
        await using var native = Assert.IsType<MySqlDataReader>(await command.ExecuteReaderAsync(cancellationToken));
        Assert.Equal(1, native.FieldCount);
        Assert.True(await native.ReadAsync(cancellationToken));
        Assert.Equal(connection.ServerThread, native.GetInt64(0));
        Assert.False(await native.ReadAsync(cancellationToken));
        Assert.False(await native.NextResultAsync(cancellationToken));
    }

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

    private sealed record ColumnRow(
        string Name,
        string Type,
        string? Collation,
        string Nullable,
        string? Default,
        string? Extra
    );

    private sealed record IndexRow(
        string Name,
        int Position,
        string Column,
        bool Unique,
        string? Direction,
        bool Full,
        string Type,
        string Availability
    );
}
