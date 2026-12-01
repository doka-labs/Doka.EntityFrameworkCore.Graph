namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Probes comparison-class receipts without granting input-domain or Graph population authority.</summary>
public sealed partial class GraphOwnerImageClassReceiptTests
{
    private const string UpsertSql = """
        INSERT INTO `InputClasses` (`Sequence`,`Input`)
        VALUES (@attempt,@input) ON DUPLICATE KEY UPDATE `Sequence`=`Sequence` RETURNING
        `Sequence`,@attempt,(`Input` <=> @input),HEX(`Input`),HEX(@input)
        """;

    private readonly GraphDatabaseFixture _fixture;
    private readonly ITestOutputHelper _output;

    public GraphOwnerImageClassReceiptTests(
        GraphDatabaseFixture fixture,
        ITestOutputHelper output
    )
    {
        _fixture = fixture;
        _output = output;
    }

    /// <summary>Uses every selected original native MariaDB profile.</summary>
    public static TheoryData<string> Targets => GraphDirectReadTests.SelectedTargets;

    /// <summary>Qualifies missing native RETURNING against a genuine bounded MySQL two-command reference.</summary>
    private async Task AssertMySqlReturningRejectionAsync(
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
            CREATE TEMPORARY TABLE `MySqlClassReference` (`Sequence` BIGINT NOT NULL PRIMARY KEY,`Input`
            VARCHAR(96) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL,UNIQUE KEY `InputIdentity`
            (`Input`)) ENGINE=InnoDB
            """,
            [],
            cancellationToken);

        try
        {
            var rejected = await Record.ExceptionAsync(() => RowsAsync(
                connection,
                transaction,
                """
                INSERT INTO `MySqlClassReference` (`Sequence`,`Input`)
                VALUES (@attempt,@input) ON DUPLICATE KEY UPDATE `Sequence`=`Sequence` RETURNING `Sequence`
                """,
                [Number("attempt", 777), Input(Capture("not-inserted"))],
                cancellationToken));

            string?[] values = ["Alpha", "alpha", null, null, "ss", "\u00df"];
            List<long> actual = [];

            for (var index = 0; index < values.Length; index++)
            {
                var attempt = index + 1L;
                await ExecuteAsync(
                    connection,
                    transaction,
                    """
                    INSERT INTO `MySqlClassReference` (`Sequence`,`Input`)
                    VALUES (@attempt,@input) ON DUPLICATE KEY UPDATE `Sequence`=`Sequence`
                    """,
                    [Number("attempt", attempt), Input(Capture(values[index]))],
                    cancellationToken);

                var row = Assert.Single(
                    await RowsAsync(
                        connection,
                        transaction,
                        values[index] is null
                            ? "SELECT `Sequence` FROM `MySqlClassReference` WHERE `Sequence`=@attempt"
                            : "SELECT `Sequence` FROM `MySqlClassReference` WHERE `Input` <=> @input",
                        values[index] is null
                            ? [Number("attempt", attempt)]
                            : [Input(Capture(values[index]))],
                        cancellationToken));

                actual.Add(Convert.ToInt64(row[0], CultureInfo.InvariantCulture));
            }

            var active = await MySqlTestSessionFacts.ReadTransactionActiveAsync(context, cancellationToken);
            Assert.Equal(
                1064,
                Assert.IsType<MySqlException>(rejected)
                    .Number);

            Assert.Equal(
                new long[]
                {
                    1,
                    1,
                    3,
                    4,
                    5,
                    5,
                },
                actual);

            Assert.True(active);
            _output.WriteLine(
                JsonSerializer.Serialize(
                    new
                    {
                        candidate = "upsert-returning-class",
                        qualification = "native-rejected",
                        error = 1064,
                        reference = "bounded-two-command-native",
                        actual,
                        active,
                    }));
        }
        finally
        {
            await ExecuteAsync(
                connection,
                transaction,
                "DROP TEMPORARY TABLE `MySqlClassReference`",
                [],
                CancellationToken.None);
        }
    }

    private static MySqlGraphNativeParameter Capture(
        string? value
    ) => MySqlGraphNativeParameter.CaptureNative(
        new MySqlParameter(
            "@input",
            MySqlDbType.VarChar)
        {
            Value = value is null
                ? DBNull.Value
                : value,
            Size = 96,
            IsNullable = true,
        });

    private static MySqlParameter Input(
        MySqlGraphNativeParameter captured
    ) => captured.CreateNativeParameter();

    private static MySqlParameter Number(
        string name,
        long value
    ) => new($$"""@{{name}}""", MySqlDbType.Int64) { Value = value };

    private static async Task ExecuteAsync(
        MySqlConnection connection,
        MySqlTransaction? transaction,
        string sql,
        IReadOnlyList<MySqlParameter> parameters,
        CancellationToken cancellationToken
    )
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;

        // WHY: Bind the prepared native parameters in their declared order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var parameterIndex = 0; parameterIndex < parameters.Count; parameterIndex++)
        {
            var parameter = parameters[parameterIndex];
            command.Parameters.Add(parameter);
        }

        await command.PrepareAsync(cancellationToken);
        Assert.True(command.IsPrepared);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<List<object?[]>> RowsAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        string sql,
        IReadOnlyList<MySqlParameter> parameters,
        CancellationToken cancellationToken
    )
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;

        // WHY: Bind the prepared native parameters in their declared order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var parameterIndex = 0; parameterIndex < parameters.Count; parameterIndex++)
        {
            var parameter = parameters[parameterIndex];
            command.Parameters.Add(parameter);
        }

        await command.PrepareAsync(cancellationToken);
        Assert.True(command.IsPrepared);
        await using var native = Assert.IsType<MySqlDataReader>(await command.ExecuteReaderAsync(cancellationToken));
        List<object?[]> result = [];
        while (await native.ReadAsync(cancellationToken))
        {
            var row = new object?[native.FieldCount];
            for (var index = 0; index < row.Length; index++)
            {
                row[index] = native.IsDBNull(index)
                    ? null
                    : native.GetValue(index);
            }

            result.Add(row);
        }

        Assert.False(await native.NextResultAsync(cancellationToken));

        return result;
    }
}
