namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphPrivateInstanceProofSchemaTests
{
    public static TheoryData<string, bool, string, string, string, string, string, int> FiniteModeCases
    {
        get
        {
            var cases = new TheoryData<string, bool, string, string, string, string, string, int>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var noEscapes in new[] { false, true })
                {
                    cases.Add(
                        target.Alias,
                        noEscapes,
                        "case-only",
                        "enum('a')",
                        "enum('A')",
                        "a",
                        "A",
                        1);

                    cases.Add(
                        target.Alias,
                        noEscapes,
                        "doubled-quote",
                        "enum('O''Brien')",
                        "enum('D''Angelo')",
                        "O'Brien",
                        "D'Angelo",
                        8);

                    cases.Add(
                        target.Alias,
                        noEscapes,
                        "backslash",
                        "enum('x\\\\y')",
                        "enum('z')",
                        noEscapes
                            ? "x\\\\y"
                            : "x\\y",
                        "z",
                        4);

                    cases.Add(
                        target.Alias,
                        noEscapes,
                        "percent",
                        "enum('x\\%')",
                        "enum('z')",
                        "x\\%",
                        "z",
                        3);

                    cases.Add(
                        target.Alias,
                        noEscapes,
                        "underscore",
                        "enum('x\\_')",
                        "enum('z')",
                        "x\\_",
                        "z",
                        3);

                    cases.Add(
                        target.Alias,
                        noEscapes,
                        "unicode",
                        "enum('\u00E9')",
                        "enum('\U0001F600')",
                        "\u00E9",
                        "\U0001F600",
                        1);

                    cases.Add(
                        target.Alias,
                        noEscapes,
                        "trailing-space",
                        "enum('a   ')",
                        "enum('bb ')",
                        "a",
                        "bb",
                        2);

                    cases.Add(
                        target.Alias,
                        noEscapes,
                        "empty-set",
                        "set('a')",
                        "set('b')",
                        "",
                        "b",
                        1);

                    cases.Add(
                        target.Alias,
                        noEscapes,
                        "comma-enum",
                        "enum('a,b')",
                        "enum('c')",
                        "a,b",
                        "c",
                        3);

                    cases.Add(
                        target.Alias,
                        noEscapes,
                        "double-quote",
                        "enum(\"a\")",
                        "enum(\"b\")",
                        "a",
                        "b",
                        1);

                    cases.Add(
                        target.Alias,
                        noEscapes,
                        "inline-bin",
                        "enum('a') COLLATE utf8mb4_bin",
                        "enum('A') COLLATE utf8mb4_bin",
                        "a",
                        "A",
                        1);

                    cases.Add(
                        target.Alias,
                        noEscapes,
                        "inline-charset",
                        "enum('a') CHARACTER SET latin1 COLLATE latin1_bin",
                        "enum('A') CHARACTER SET latin1 COLLATE latin1_bin",
                        "a",
                        "A",
                        1);

                    if (target.IsMariaDb)
                    {
                        var wide = new string('a', CompleteKeyLabelLength);
                        cases.Add(
                            target.Alias,
                            noEscapes,
                            "complete-key-boundary",
                            $$"""enum('{{wide}}')""",
                            "enum('b')",
                            wide,
                            "b",
                            CompleteKeyLabelLength);
                    }
                    else
                    {
                        // WHY: MySQL limits each ENUM label to 255 characters. The wider MariaDB boundary is a
                        // native negative there, and the actual MySQL maximum is exercised too.
                        var nativeMaximum = new string('a', 255);
                        cases.Add(
                            target.Alias,
                            noEscapes,
                            "native-enum-boundary",
                            $$"""enum('{{nativeMaximum}}')""",
                            "enum('b')",
                            nativeMaximum,
                            "b",
                            255);
                    }
                }

                cases.Add(
                    target.Alias,
                    false,
                    "escaped-quote",
                    "enum('O\\'Brien')",
                    "enum('x')",
                    "O'Brien",
                    "x",
                    7);
            }

            return cases;
        }
    }

    private static MySqlGraphNativeColumnFacts.Address ColumnAddress(
        IProperty property
    )
    {
        var entity = property.DeclaringType as IEntityType
            ?? throw new InvalidOperationException("The finite field has no actual entity owner.");

        var table = StoreObjectIdentifier.Table(
            entity.GetTableName()
            ?? throw new InvalidOperationException("The finite field has no actual table."),
            entity.GetSchema());

        return new MySqlGraphNativeColumnFacts.Address(
            table.Schema,
            table.Name,
            property.GetColumnName(table)
            ?? throw new InvalidOperationException("The finite field has no actual physical column."));
    }

    private static async Task<NativeContext> OpenFiniteContextAsync(
        NativeDatabase database,
        bool noEscapes,
        string first,
        string second,
        CancellationToken cancellationToken
    )
    {
        var options = new DbContextOptionsBuilder<NativeContext>();
        database.ConfigureOptions(options, pooling: false, reset: true);
        var context = new NativeContext(options.Options)
        {
            Configuration = model => ConfigureRange<string>(model, first, second, first),
            EngineVersion = database.Target.ServerVersion,
        };

        try
        {
            database.TrackContext(context);
            var transport = new MySqlConnectionStringBuilder(
                context.Database.GetDbConnection()
                    .ConnectionString)
            {
                NoBackslashEscapes = noEscapes,
                IgnorePrepare = false,
            };

            // WHY: The connector's text lexer uses its connection option, not a later SET command.
            // Keep that option aligned while deliberately exercising both actual native SQL modes.
            context.Database.SetConnectionString(transport.ConnectionString);
            await context.Database.OpenConnectionAsync(cancellationToken);
            await using var mode = context
                .Database
                .GetDbConnection()
                .CreateCommand();

            mode.CommandText = "SET SESSION sql_mode = REPLACE(@@sql_mode, 'ANSI_QUOTES', '')";
            await mode.ExecuteNonQueryAsync(cancellationToken);
            mode.CommandText = noEscapes
                ? "SET SESSION sql_mode = CONCAT(@@sql_mode, ',NO_BACKSLASH_ESCAPES')"
                : "SET SESSION sql_mode = REPLACE(@@sql_mode, 'NO_BACKSLASH_ESCAPES', '')";

            await mode.ExecuteNonQueryAsync(cancellationToken);

            return context;
        }
        catch
        {
            await context.DisposeAsync();

            throw;
        }
    }

    private static async Task InsertRangeAsync(
        NativeContext context,
        byte kind,
        object value,
        CancellationToken operationCancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        // WHY: Parameters exercise the generated native type without SQL-literal rounding or escaping.
        var source = kind == 0
            ? "RangeA"
            : "RangeB";

        command.CommandText = $$"""
            INSERT INTO `RangeProofs` (`GraphAddress0`, `GraphAddress1`, `PrivateVersion`) SELECT @kind, `Id`,
            @version FROM `{{source}}`
            """;

        Add("@kind", kind);
        var mapping = context
            .Model
            .GetEntityTypes()
            .Single(entity => entity.GetTableName() == source)
            .FindProperty("Id")!.GetRelationalTypeMapping();

        Add("@value", mapping.Converter?.ConvertToProvider(value) ?? value, mapping.DbType);
        var version = context
            .Model
            .GetEntityTypes()
            .Single(entity => entity.GetTableName() == "RangeProofs")
            .FindProperty("PrivateVersion")!.GetRelationalTypeMapping();

        Add("@version", version.Converter?.ConvertToProvider(Guid.Empty) ?? Guid.Empty, version.DbType);
        var proofSql = command.CommandText;
        command.CommandText = $$"""INSERT INTO `{{source}}` (`Id`) VALUES (@value)""";
        await PrepareFixtureCommandAsync(command, operationCancellationToken: operationCancellationToken);
        await command.ExecuteNonQueryAsync(operationCancellationToken);
        command.CommandText = proofSql;
        await PrepareFixtureCommandAsync(command, operationCancellationToken: operationCancellationToken);
        await command.ExecuteNonQueryAsync(operationCancellationToken);

        return;

        void Add(
            string name,
            object parameterValue,
            DbType? dbType = null
        )
        {
            var parameter = command.CreateParameter();
            parameter.ParameterName = name;
            parameter.Value = parameterValue;

            if (dbType is { } actualType)
            {
                parameter.DbType = actualType;
            }

            command.Parameters.Add(parameter);
        }
    }

    private static async Task PrepareFixtureCommandAsync(
        DbCommand command,
        CancellationToken operationCancellationToken
    )
    {
        // WHY: This fixture checks stored representation, not the connector's text-literal
        // serializer. Binary protocol keeps Guid bytes intact under NO_BACKSLASH_ESCAPES.
        await command.PrepareAsync(operationCancellationToken);

        if (command is not MySqlCommand { IsPrepared: true })
        {
            throw new InvalidOperationException("The schema fixture requires an actual prepared native statement.");
        }
    }
}
