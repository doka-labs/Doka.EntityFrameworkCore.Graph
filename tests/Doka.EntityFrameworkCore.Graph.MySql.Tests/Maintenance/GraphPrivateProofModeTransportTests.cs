namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Distinguishes native CHECK behavior from mode-sensitive text parameter transport.</summary>
public sealed class GraphPrivateProofModeTransportTests
{
    private readonly GraphDatabaseFixture _servers;

    public GraphPrivateProofModeTransportTests(
        GraphDatabaseFixture servers
    )
    {
        _servers = servers;
    }

    /// <summary>Uses the same caller modes as the unchanged Graph literal enforcement matrix.</summary>
    public static TheoryData<string, string> Modes
    {
        get
        {
            var result = new TheoryData<string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var mode in new[] { string.Empty, "NO_BACKSLASH_ESCAPES", "ANSI_QUOTES,NO_BACKSLASH_ESCAPES" })
                {
                    result.Add(target.Alias, mode);
                }
            }

            return result;
        }
    }

    /// <summary>
    /// Observes actual sent bytes and tests the same value through genuine prepared binary parameters.
    /// </summary>
    [Theory]
    [MemberData(nameof(Modes))]
    public async Task HexAsync_ActualParameterBytesAndPreparedInsert_IsolateTheInstalledCheck(
        string target,
        string sqlMode
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        await context.Database.ExecuteSqlRawAsync("SET SESSION sql_mode={0}", [sqlMode], cancellationToken);
        const string actual = "\\x09";
        const string expectedHex = "5C783039";
        var entity = context
            .GetService<IDesignTimeModel>()
            .Model
            .FindEntityType(typeof(TransportValue))!;

        var property = entity.FindProperty(nameof(TransportValue.Value))!;
        var policy = new MySqlGraphModelPolicy(
            context.GetService<IRelationalTypeMappingSource>(),
            context.GetService<ISqlGenerationHelper>());

        var check = policy.ComponentLiteralCheckSql(
            (IConventionEntityType)entity,
            (IConventionProperty)property,
            new GraphConstantValue(typeof(string), actual));

        await MaintenanceFixture.ExecuteAsync(
            context,
            $$"""
            CREATE TABLE `ModeTransport` (`Value` varchar(64) CHARACTER
            SET utf8mb4 COLLATE utf8mb4_bin NOT NULL, CONSTRAINT `ModeTransportCheck` CHECK ({{check}}))
            ENGINE=InnoDB
            """,
            cancellationToken);

        // Act
        var textHex = await HexAsync(context, actual, false, cancellationToken);
        var binaryHex = await HexAsync(context, actual, true, cancellationToken);
        var constantHex = await ScalarAsync(
            context,
            "SELECT HEX(CONVERT(X'5C783039' USING utf8mb4))",
            cancellationToken);

        var clause = await GraphPrivateProofStorageTests.ReadCheckClauseAsync(
            context,
            "ModeTransport",
            "ModeTransportCheck",
            true,
            cancellationToken);

        var text = await Record.ExceptionAsync(() => InsertAsync(context, actual, false, cancellationToken));
        var prepared = await Record.ExceptionAsync(() => InsertAsync(context, actual, true, cancellationToken));
        var rejected = await Record.ExceptionAsync(() => InsertAsync(context, actual + "!", true, cancellationToken));
        var stored = await ScalarAsync(context, "SELECT HEX(`Value`) FROM `ModeTransport`", cancellationToken);

        // Assert
        var evidence = JsonSerializer.Serialize(
            new
            {
                sqlMode,
                check,
                textHex,
                binaryHex,
                constantHex,
                clause,
                stored,
                prepared = prepared?.ToString(),
                rejected = rejected?.ToString(),
                text = text?.ToString(),
            });

        Assert.True(
            binaryHex == expectedHex
            && constantHex == expectedHex
            && prepared is null
            && rejected is MySqlException
            && stored == expectedHex,
            evidence);

        var noBackslash = sqlMode.Contains("NO_BACKSLASH_ESCAPES", StringComparison.Ordinal);
        Assert.Equal(
            noBackslash
                ? "5C5C783039"
                : expectedHex,
            textHex);

        Assert.Equal(noBackslash, text is MySqlException);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    private static async Task<string?> HexAsync(
        NativeContext context,
        string value,
        bool prepared,
        CancellationToken cancellationToken
    )
    {
        await using var command = Command(context, "SELECT HEX(@value)", value);

        if (prepared)
        {
            await command.PrepareAsync(cancellationToken);
            Assert.True(command.IsPrepared);
        }
        else
        {
            Assert.False(command.IsPrepared);
        }

        return (string?)await command.ExecuteScalarAsync(cancellationToken);
    }

    private static async Task InsertAsync(
        NativeContext context,
        string value,
        bool prepared,
        CancellationToken cancellationToken
    )
    {
        await using var command = Command(context, "INSERT INTO `ModeTransport` (`Value`) VALUES (@value)", value);

        if (prepared)
        {
            await command.PrepareAsync(cancellationToken);
            Assert.True(command.IsPrepared);
        }
        else
        {
            Assert.False(command.IsPrepared);
        }

        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static MySqlCommand Command(
        NativeContext context,
        string sql,
        string value
    )
    {
        var connection = Assert.IsType<MySqlConnection>(context.Database.GetDbConnection());
        var command = connection.CreateCommand();
        command.Transaction = (MySqlTransaction?)context.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = sql;
        var parameter = command.CreateParameter();
        parameter.ParameterName = "@value";
        parameter.Value = value;
        command.Parameters.Add(parameter);

        return command;
    }

    private static async Task<string?> ScalarAsync(
        NativeContext context,
        string sql,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.CommandText = sql;

        return (string?)await command.ExecuteScalarAsync(cancellationToken);
    }

    private static void Configure(
        ModelBuilder model
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        model
            .Entity<TransportValue>()
            .ToTable("TransportTypeMappings")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<TransportValue>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<TransportValue>()
            .Property(row => row.Value)
            .HasMaxLength(64)
            .IsRequired();
    }

    /// <summary>Supplies the actual selected Graph CHECK scalar mapping.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class TransportValue
    {
        /// <summary>Gets or sets the physical fixture identity.</summary>
        public int Id { get; set; }

        /// <summary>Gets or sets the mapped text value used by the actual producer.</summary>
        public string Value { get; set; } = string.Empty;
    }
}
