namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Separates native numeric and string literal comparison on actual mapped text columns.</summary>
public sealed class GraphPrivateProofLiteralTypeTests
{
    private readonly GraphDatabaseFixture _servers;

    public GraphPrivateProofLiteralTypeTests(
        GraphDatabaseFixture servers
    )
    {
        _servers = servers;
    }

    /// <summary>Uses the same selected real server profiles as installed proof qualification.</summary>
    public static TheoryData<string> Targets => GraphPrivateProofStorageTests.Targets;

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Checks native column, binary-parameter and installed-constraint behavior together.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task InsertAsync_NativeTextDomain_DistinguishesNumericAndStringCheckLiterals(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            ConfigureLiteralChecks,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);

        // Act
        var numberAccepted = await Record.ExceptionAsync(() => InsertAsync(
            context,
            "NumericLiteralCheck",
            1,
            "01",
            cancellationToken));

        var stringRejected = await Record.ExceptionAsync(() => InsertAsync(
            context,
            "StringLiteralCheck",
            1,
            "01",
            cancellationToken));

        var stringAccepted = await Record.ExceptionAsync(() => InsertAsync(
            context,
            "StringLiteralCheck",
            1,
            "1",
            cancellationToken));

        var numberRejected = await Record.ExceptionAsync(() => InsertAsync(
            context,
            "NumericLiteralCheck",
            2,
            "2",
            cancellationToken));

        var numberClause = await ClauseAsync(context, "NumericLiteralCheck", cancellationToken);
        var stringClause = await ClauseAsync(context, "StringLiteralCheck", cancellationToken);

        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.CommandText = """
        SELECT HEX(`Value`),`Value`=1,`Value`='1',@value=1,@value='1' FROM `NumericLiteralCheck`
        WHERE `Id`=1
        """;

        var parameter = command.CreateParameter();
        parameter.ParameterName = "@value";
        parameter.Value = "01";
        command.Parameters.Add(parameter);
        await command.PrepareAsync(cancellationToken);
        Assert.True(
            Assert.IsType<MySqlCommand>(command)
                .IsPrepared);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var native = Assert.IsType<MySqlDataReader>(reader);
        var firstRowRead = await native.ReadAsync(cancellationToken);
        var storedHex = native.GetString(0);
        var columnMatchesNumber = native.GetBoolean(1);
        var columnMatchesString = native.GetBoolean(2);
        var parameterMatchesNumber = native.GetBoolean(3);
        var parameterMatchesString = native.GetBoolean(4);
        var secondRowRead = await native.ReadAsync(cancellationToken);
        var nextResultRead = await native.NextResultAsync(cancellationToken);

        // Assert
        var evidence = JsonSerializer.Serialize(
            new
            {
                numberClause,
                stringClause,
                numberAccepted = numberAccepted?.ToString(),
                stringRejected = stringRejected?.ToString(),
                stringAccepted = stringAccepted?.ToString(),
                numberRejected = numberRejected?.ToString(),
            });

        Assert.True(numberAccepted is null && stringAccepted is null, evidence);
        var checkViolation = MySqlTestSessionFacts.IsMariaDb(context)
            ? 4025
            : 3819;

        Assert.Equal(
            checkViolation,
            Assert.IsType<MySqlException>(stringRejected)
                .Number);

        Assert.Equal(
            checkViolation,
            Assert.IsType<MySqlException>(numberRejected)
                .Number);

        Assert.NotEqual(numberClause, stringClause);
        Assert.True(firstRowRead);
        Assert.Equal("3031", storedHex);
        Assert.True(columnMatchesNumber);
        Assert.False(columnMatchesString);
        Assert.True(parameterMatchesNumber);
        Assert.False(parameterMatchesString);
        Assert.False(secondRowRead);
        Assert.False(nextResultRead);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    private static void ConfigureLiteralChecks(
        ModelBuilder model
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        model
            .HasCharSet("utf8mb4")
            .UseCollation("utf8mb4_bin");

        foreach (var (table, sql) in new[]
            {
                ("NumericLiteralCheck", "`Value` = 1"), ("StringLiteralCheck", "`Value` = '1'"),
            })
        {
            var entity = model.SharedTypeEntity<Dictionary<string, object>>(table);
            entity
                .Property<int>("Id")
                .ValueGeneratedNever();

            entity.HasKey("Id");
            entity
                .Property<string>("Value")
                .HasMaxLength(32)
                .IsRequired();

            entity.ToTable(table, builder => builder.HasCheckConstraint(table + "Constraint", sql));
            entity.UseStorageEngine("InnoDB");
        }
    }

    private static async Task InsertAsync(
        NativeContext context,
        string table,
        int id,
        string value,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.CommandText = $$"""
            INSERT INTO {{
                context
                    .GetService<ISqlGenerationHelper>()
                    .DelimitIdentifier(table)
            }} (`Id`,`Value`) VALUES (@id,@value)
            """;

        var identity = command.CreateParameter();
        identity.ParameterName = "@id";
        identity.Value = id;
        command.Parameters.Add(identity);
        var parameter = command.CreateParameter();
        parameter.ParameterName = "@value";
        parameter.Value = value;
        command.Parameters.Add(parameter);
        await command.PrepareAsync(cancellationToken);
        Assert.True(
            Assert.IsType<MySqlCommand>(command)
                .IsPrepared);

        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<string> ClauseAsync(
        NativeContext context,
        string table,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.CommandText = MySqlTestSessionFacts.IsMariaDb(context)
            ? """
            SELECT HEX(CHECK_CLAUSE) FROM information_schema.CHECK_CONSTRAINTS
            WHERE CONSTRAINT_SCHEMA=DATABASE() AND TABLE_NAME=@table AND CONSTRAINT_NAME=@constraint
            """
            : """
            SELECT HEX(c.CHECK_CLAUSE) FROM information_schema.CHECK_CONSTRAINTS c
            JOIN information_schema.TABLE_CONSTRAINTS t ON t.CONSTRAINT_SCHEMA=c.CONSTRAINT_SCHEMA AND
            t.CONSTRAINT_NAME=c.CONSTRAINT_NAME
            WHERE t.CONSTRAINT_SCHEMA=DATABASE() AND t.TABLE_NAME=@table AND t.CONSTRAINT_TYPE='CHECK' AND
            c.CONSTRAINT_NAME=@constraint
            """;

        var name = command.CreateParameter();
        name.ParameterName = "@table";
        name.Value = table;
        command.Parameters.Add(name);
        var constraint = command.CreateParameter();
        constraint.ParameterName = "@constraint";
        constraint.Value = table + "Constraint";
        command.Parameters.Add(constraint);

        return (string)(await command.ExecuteScalarAsync(cancellationToken)
            ?? throw new InvalidOperationException("The real mapped CHECK constraint is missing."));
    }
}
