namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeLongUniqueDictionaryTests
{
    /// <summary>Uses the selected real MariaDB releases and their original native readers.</summary>
    public static TheoryData<string> Targets => GraphDirectReadTests.SelectedTargets;

    /// <summary>
    /// Records an unavailable research candidate while consuming the actual native indexed reference.
    /// </summary>
    private async Task AssertMySqlCandidateRejectionAsync(
        NativeContext context,
        MySqlConnection connection,
        CancellationToken cancellationToken
    )
    {
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var transaction = Assert.IsType<MySqlTransaction>(host.GetDbTransaction());
        await ExecuteAsync(
            connection,
            transaction,
            """
            CREATE TEMPORARY TABLE `MySqlDictionaryReference` (`Id` BIGINT NOT NULL PRIMARY KEY,`Owner`
            VARCHAR(96) CHARACTER
            SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL,KEY `OwnerLookup` (`Owner`)) ENGINE=InnoDB
            """,
            [],
            cancellationToken);

        try
        {
            string[] owners = ["Alpha", "alpha", "ss", "\u00df"];

            for (var index = 0; index < owners.Length; index++)
            {
                await ExecuteAsync(
                    connection,
                    transaction,
                    """INSERT INTO `MySqlDictionaryReference` (`Id`,`Owner`) VALUES (@id,@owner)""",
                    [Parameter("id", index + 1L), Parameter("owner", owners[index])],
                    cancellationToken);
            }

            // WHY: This research form needs unprefixed, lossless LONGTEXT uniqueness. MySQL's
            // real rejection is qualification evidence; it must not become a skipped target.
            var rejected = await Record.ExceptionAsync(() => ExecuteAsync(
                connection,
                transaction,
                """
                CREATE TEMPORARY TABLE `MySqlLongDictionaryCandidate` (`Input` LONGTEXT NULL,UNIQUE KEY
                `InputIdentity` (`Input`)) ENGINE=InnoDB
                """,
                [],
                cancellationToken));

            var caseRows = await RowsAsync(
                connection,
                transaction,
                """
                SELECT `Id` FROM `MySqlDictionaryReference` FORCE INDEX (`OwnerLookup`) WHERE `Owner`=@value
                ORDER BY `Id`
                """,
                [Parameter("value", "ALPHA")],
                cancellationToken);

            var expansionRows = await RowsAsync(
                connection,
                transaction,
                """
                SELECT `Id` FROM `MySqlDictionaryReference` FORCE INDEX (`OwnerLookup`) WHERE `Owner`=@value
                ORDER BY `Id`
                """,
                [Parameter("value", "\u00df")],
                cancellationToken);

            var active = await MySqlTestSessionFacts.ReadTransactionActiveAsync(context, cancellationToken);
            AssertCandidateRejected(rejected, caseRows, expansionRows);

            Assert.True(active);
            _output.WriteLine(
                JsonSerializer.Serialize(
                    new
                    {
                        candidate = "unprefixed-longtext-unique",
                        qualification = "native-rejected",
                        error = 1170,
                        reference = "native-indexed-equality",
                        caseRows,
                        expansionRows,
                        active,
                    }));
        }
        finally
        {
            await ExecuteAsync(
                connection,
                transaction,
                "DROP TEMPORARY TABLE IF EXISTS `MySqlLongDictionaryCandidate`",
                [],
                CancellationToken.None);

            await ExecuteAsync(
                connection,
                transaction,
                "DROP TEMPORARY TABLE `MySqlDictionaryReference`",
                [],
                CancellationToken.None);
        }
    }

    private static void AssertCandidateRejected(
        Exception? rejected,
        IReadOnlyList<object?[]> caseRows,
        IReadOnlyList<object?[]> expansionRows
    )
    {
        Assert.Equal(
            1170,
            Assert.IsType<MySqlException>(rejected)
                .Number);

        Assert.Equal(
            new long[] { 1, 2 },
            caseRows.Select(row => Convert.ToInt64(row[0], CultureInfo.InvariantCulture)));

        Assert.Equal(
            new long[] { 3, 4 },
            expansionRows.Select(row => Convert.ToInt64(row[0], CultureInfo.InvariantCulture)));
    }

    private static MySqlParameter Parameter(
        string name,
        object? value
    ) => new(
        $$"""@{{name}}""",
        true switch
        {
            _ when value is byte[] => MySqlDbType.Blob,
            _ when value is string or null => MySqlDbType.LongText,
            _ => MySqlDbType.Int64,
        }) { Value = value ?? DBNull.Value };

    private static async Task<Admission> AdmitAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        string table,
        IReadOnlyList<Input> inputs,
        CancellationToken cancellationToken
    )
    {
        var parameters = inputs
            .SelectMany((input, index)
                => new[] { Parameter("s" + index, input.Sequence), Parameter("v" + index, input.Value) })
            .ToArray();

        var sql = $$"""
            INSERT IGNORE INTO `{{table}}` (`Sequence`,`Input`) VALUES {{
                string.Join(
                    ',',
                    Enumerable
                        .Range(0, inputs.Count)
                        .Select(index => $$"""(@s{{index}},@v{{index}})"""))
            }} RETURNING `Sequence`
            """;

        List<long> sequences = [];
        int affected;
        await using (var command = Command(connection, transaction, sql, parameters))
        {
            await using var native = Assert.IsType<MySqlDataReader>(
                await command.ExecuteReaderAsync(cancellationToken));

            Assert.Equal(1, native.FieldCount);
            Assert.Equal("Sequence", native.GetName(0));
            while (await native.ReadAsync(cancellationToken))
            {
                sequences.Add(native.GetInt64(0));
            }

            Assert.False(await native.NextResultAsync(cancellationToken));
            affected = native.RecordsAffected;
        }

        var warnings = await WarningsAsync(connection, transaction, cancellationToken);
        Assert.All(warnings, warning => Assert.Equal(1062, warning.Code));
        var count = await CountAsync(
            connection,
            transaction,
            $$"""SELECT COUNT(*) FROM `{{table}}`""",
            cancellationToken);

        Assert.Equal(sequences.Count, count);

        return new Admission(sequences, affected, warnings, count);
    }

    private static async Task<IReadOnlyList<Warning>> WarningsAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        CancellationToken cancellationToken
    )
    {
        var rows = await RowsAsync(connection, transaction, "SHOW WARNINGS", [], cancellationToken);

        return rows
            .Select(row => new Warning(
                (string)row[0]!,
                Convert.ToInt32(row[1], CultureInfo.InvariantCulture),
                (string)row[2]!))
            .ToArray();
    }

    private static async Task<object> RequireSchemaAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        string table,
        CancellationToken cancellationToken
    )
    {
        var create = await RowsAsync(
            connection,
            transaction,
            $$"""SHOW CREATE TABLE `{{table}}`""",
            [],
            cancellationToken);

        var ddl = Assert.IsType<string>(
            Assert
                .Single(create)[1]);

        Assert.Contains("ENGINE=InnoDB", ddl, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("USING HASH", ddl, StringComparison.OrdinalIgnoreCase);
        var columns = await RowsAsync(
            connection,
            transaction,
            $$"""SHOW FULL COLUMNS FROM `{{table}}`""",
            [],
            cancellationToken);

        Assert.Equal(s_expectedStringSequenceInput, columns.Select(row => (string)row[0]!));
        Assert.Equal("YES", columns[1][3]);
        var indexes = await RowsAsync(
            connection,
            transaction,
            $$"""SHOW INDEX FROM `{{table}}`""",
            [],
            cancellationToken);

        Assert.Equal(2, indexes.Count);
        Assert.All(indexes, row => Assert.Null(row[7]));
        var identity = Assert.Single(indexes, row => Equals(row[2], "InputIdentity"));
        Assert.Equal(0L, Convert.ToInt64(identity[1], CultureInfo.InvariantCulture));
        Assert.Equal("Input", identity[4]);

        return new
        {
            create,
            columns,
            indexes,
        };
    }

    private static async Task RequireNativeEqualityAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        string column,
        object first,
        object second,
        bool expected,
        CancellationToken cancellationToken,
        long child = 1
    )
    {
        var sql = $$"""
            SELECT c.`{{column}}` <=> @first,c.`{{column}}` <=> @second FROM `DictionaryChildren` c
            WHERE c.`Scope`=7 AND c.`Id`=@child
            """;

        var values = Assert.Single(
            await RowsAsync(
                connection,
                transaction,
                sql,
                [Parameter("first", first), Parameter("second", second), Parameter("child", child)],
                cancellationToken));

        Assert.Equal(1L, Convert.ToInt64(values[0], CultureInfo.InvariantCulture));
        Assert.Equal(
            expected
                ? 1L
                : 0L,
            Convert.ToInt64(values[1], CultureInfo.InvariantCulture));
    }

    private static Task<IReadOnlyList<object?[]>> DirectChildrenAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        int children,
        int lastInput,
        CancellationToken cancellationToken
    )
    {
        var values = new[]
        {
            "Alpha",
            "alpha",
            "\u00df",
            "ss",
            "left",
            "right",
            "nul\0tail",
            "nul\0tail",
        };

        var parameters = values
            .Take(lastInput)
            .Select((value, index) => Parameter("v" + index, value))
            .Append(Parameter("children", children))
            .ToArray();

        var sql = $$"""
            SELECT c.`Scope`,c.`Id` FROM `DictionaryChildren` c WHERE c.`Id`<=@children AND ({{
                string.Join(
                    " OR ",
                    Enumerable
                        .Range(0, lastInput)
                        .Select(index => $$"""c.`Owner`=@v{{index}}"""))
            }})
            ORDER BY c.`Scope`,c.`Id`
            """;

        return RowsAsync(connection, transaction, sql, parameters, cancellationToken);
    }

    private static async Task<IReadOnlyDictionary<string, long>> HandlersAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        CancellationToken cancellationToken
    )
    {
        var rows = await RowsAsync(
            connection,
            transaction,
            "SHOW SESSION STATUS LIKE 'Handler_read%'",
            [],
            cancellationToken);

        return rows.ToDictionary(
            row => (string)row[0]!,
            row => Convert.ToInt64(row[1], CultureInfo.InvariantCulture),
            StringComparer.Ordinal);
    }

    private static async Task<IReadOnlyList<object?[]>> RowsAsync(
        MySqlConnection connection,
        MySqlTransaction? transaction,
        string sql,
        IReadOnlyList<MySqlParameter> parameters,
        CancellationToken cancellationToken
    )
    {
        await using var command = Command(connection, transaction, sql, parameters);
        await using var native = Assert.IsType<MySqlDataReader>(await command.ExecuteReaderAsync(cancellationToken));
        List<object?[]> rows = [];
        while (await native.ReadAsync(cancellationToken))
        {
            var row = new object?[native.FieldCount];
            for (var index = 0; index < row.Length; index++)
            {
                row[index] = native.IsDBNull(index)
                    ? null
                    : native.GetValue(index);
            }

            rows.Add(row);
        }

        Assert.False(await native.NextResultAsync(cancellationToken));

        return rows;
    }

    private static async Task<long> CountAsync(
        MySqlConnection connection,
        MySqlTransaction? transaction,
        string sql,
        CancellationToken cancellationToken
    )
    {
        var row = Assert.Single(await RowsAsync(connection, transaction, sql, [], cancellationToken));

        return Convert.ToInt64(row[0], CultureInfo.InvariantCulture);
    }

    private static async Task ExecuteAsync(
        MySqlConnection connection,
        MySqlTransaction? transaction,
        string sql,
        IReadOnlyList<MySqlParameter> parameters,
        CancellationToken cancellationToken
    )
    {
        await using var command = Command(connection, transaction, sql, parameters);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
