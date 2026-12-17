using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphJournalTests
{
    /// <summary>Gets each native profile with missing graph, source and destination principals.</summary>
    public static TheoryData<string, string> Corruptions
    {
        get
        {
            var cases = new TheoryData<string, string>();

            foreach (var target in MariaDbTarget.Selected())
            {
                cases.Add(target.Alias, "instance");
                cases.Add(target.Alias, "source");
                cases.Add(target.Alias, "destination");
            }

            return cases;
        }
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Corruptions))]
    public async Task InstallGraphJournal_ExistingDanglingReference_FailsBeforeCreatingTables(
        string target,
        string missing
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateUnmappedAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await host.Database.OpenConnectionAsync(cancellationToken);
        await SeedAsync(host, cancellationToken);

        // WHY: Reenabling foreign keys does not retroactively validate damaged originals.
        // Only the isolated corruption step runs without checks on this connection.
        await host.Database.ExecuteSqlRawAsync("SET SESSION foreign_key_checks = 0", cancellationToken);

        try
        {
            var deletion = missing switch
            {
                "instance" => "DELETE FROM `Inventory` WHERE `Id` = 'graph'",
                "source" => "DELETE FROM `Member` WHERE `Id` = 'A'",
                "destination" => "DELETE FROM `Member` WHERE `Id` = 'C'",
                _ => throw new ArgumentOutOfRangeException(nameof(missing)),
            };

            await host.Database.ExecuteSqlRawAsync(deletion, cancellationToken);
        }
        finally
        {
            await host.Database.ExecuteSqlRawAsync("SET SESSION foreign_key_checks = 1", CancellationToken.None);
        }

        // Act
        var failure = await Record.ExceptionAsync(() => MigrateAsync(host, cancellationToken));
        var tables = await host
            .Database
            .SqlQueryRaw<long>(
                """
                SELECT COUNT(*) AS Value FROM information_schema.TABLES
                WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME IN ('doka_graph_capture', 'doka_graph_changes')
                """)
            .SingleAsync(cancellationToken);

        // Assert
        var error = Assert.IsType<MySqlException>(failure);
        if (database.Target.IsMariaDb)
        {
            Assert.Equal("45000", error.SqlState);
            Assert.Contains("Graph journal requires intact graph references", error.Message, StringComparison.Ordinal);
        }
        else
        {
            Assert.Equal(1242, error.Number);
        }

        Assert.Equal(0, tables);
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task ExecuteAsync_MissingTrigger_UsesFullCaptureBeforeCallback(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await InstallAsync(host, cancellationToken);
        await host.Database.ExecuteSqlRawAsync("DROP TRIGGER `doka_graph_E_UPDATE`", cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var result = new Result();
        long captures = -1;

        // Act
        await Capture(host)
            .ExecuteAsync(
                async (_, writeCancellationToken) =>
                {
                    captures = await CapturesAsync(host, writeCancellationToken);
                    await host.Database.ExecuteSqlRawAsync(
                        "UPDATE `Link` SET `Target` = 'f' WHERE `Source` = 'b'",
                        writeCancellationToken);
                },
                result.ReadAsync,
                cancellationToken);

        // Assert
        Assert.Equal(0, captures);
        Assert.Equal([("A", "F"), ("B", "F")], result.Added);
        Assert.Equal([("A", "C"), ("B", "C")], result.Removed);
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task ExecuteAsync_AdditionalCascadingForeignKey_ReportsUnjournaledDeletions(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await InstallAsync(host, cancellationToken);

        // WHY: Cascades bypass row triggers. An extra parent outside the EF model must
        // disqualify the journal before the callback deletes that parent.
        await host.Database.ExecuteSqlRawAsync("CREATE TABLE `Owner` LIKE `Inventory`", cancellationToken);
        await host.Database.ExecuteSqlRawAsync("INSERT INTO `Owner` (`Id`) VALUES ('graph')", cancellationToken);
        await host.Database.ExecuteSqlRawAsync(
            """
            ALTER TABLE `Link` ADD CONSTRAINT `ExtraOwner`
            FOREIGN KEY (`Inventory`) REFERENCES `Owner` (`Id`) ON DELETE CASCADE
            """,
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var result = new Result();
        long captures = -1;

        // Act
        await Capture(host)
            .ExecuteAsync(
                async (_, writeCancellationToken) =>
                {
                    captures = await CapturesAsync(host, writeCancellationToken);
                    await host.Database.ExecuteSqlRawAsync(
                        "DELETE FROM `Owner` WHERE `Id` = 'graph'",
                        writeCancellationToken);
                },
                result.ReadAsync,
                cancellationToken);

        // Assert
        Assert.Equal(0, captures);
        Assert.Empty(result.Added);
        Assert.Equal([("A", "B"), ("A", "C"), ("B", "C"), ("D", "E")], result.Removed);
        Assert.Equal(0, result.Direct);
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(MariaDbTargets))]
    public async Task VerifyWave_IgnoredDuplicate_RejectsFalseExhaustion(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);

        // WHY: An ignored duplicate reports zero inserted rows, just like a completed
        // frontier. Only the warning proof distinguishes the two outcomes.
        const string statement = $"""
            BEGIN NOT ATOMIC
                DECLARE dg_depth BIGINT DEFAULT 0;
                DECLARE dg_rows BIGINT;
                DECLARE dg_warnings BIGINT;
                INSERT IGNORE INTO Inventory (Id) VALUES ('graph');
                {MySqlGraphJournalWalk.VerifyWave}
            END
            """;

        // Act
        var failure = await Record.ExceptionAsync(() => host.Database.ExecuteSqlRawAsync(statement, cancellationToken));

        // Assert
        var error = Assert.IsType<MySqlException>(failure);
        Assert.Equal("45000", error.SqlState);
        Assert.Contains("Graph frontier lacks an exact transition", error.Message, StringComparison.Ordinal);
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(MariaDbTargets))]
    public async Task CountStatement_IgnoredDuplicate_RejectsZeroRowReceipt(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        var connection = host.Database.GetDbConnection();
        await host.Database.OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = MySqlGraphJournalWalk.CountStatement(
            "INSERT IGNORE INTO Inventory (Id) VALUES ('graph')");

        // Act
        var receipt = await command.ExecuteScalarAsync(cancellationToken);

        // Assert
        Assert.Equal(-1L, Convert.ToInt64(receipt, CultureInfo.InvariantCulture));
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task AddEdgeAsync_RecursionLimitBelowPathDepth_PublishesBothCompleteFrontiers(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await InstallAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        await host.Database.ExecuteSqlRawAsync(
            database.Target.IsMariaDb
                ? "SET SESSION max_recursive_iterations = 1"
                : "SET SESSION cte_max_recursion_depth = 1",
            cancellationToken);

        var result = new Result();
        using var observation = database.Probe.Observe();

        // Act
        await Capture(host)
            .AddEdgeAsync("c", "d", result.ReadAsync, cancellationToken);

        // Assert
        AssertCaptured(database);
        Assert.Equal([("A", "D"), ("A", "E"), ("B", "D"), ("B", "E"), ("C", "D"), ("C", "E")], result.Added);
        Assert.Empty(result.Removed);
        Assert.Equal(1, result.Direct);
    }

    private Task<NativeDatabase> CreateUnmappedAsync(
        string target,
        CancellationToken cancellationToken
    ) => _fixture.CreateDatabaseAsync(target, Configure, false, false, cancellationToken);

    private Task<NativeDatabase> CreateAsync(
        string target,
        CancellationToken cancellationToken
    ) => _fixture.CreateDatabaseAsync(
        target,
        MariaDbTarget.Resolve(target)
            .IsMariaDb
            ? Configure
            : ConfigurePreferred,
        false,
        false,
        cancellationToken);

    private static void ConfigurePreferred(
        ModelBuilder model
    )
    {
        Configure(model);
        model.HasGraph<Membership>(graph => graph.PreferChangeJournal());
    }

    private static MySqlGraphJournalDefinition Definition(
        NativeContext host
    ) => host.Database.IsMariaDb()
        ? s_definition
        : MySqlGraphJournalDefinition.Parse("mysql-v2:Inventory|Id|Member|Inventory|Id|Link|Inventory|Source|Target");

    private static async Task InstallAsync(
        NativeContext host,
        CancellationToken cancellationToken
    )
    {
        if (host.Database.IsMariaDb())
        {
            await MigrateAsync(host, cancellationToken);
            host.EnableGraphJournal(s_definition);
        }
        else
        {
            // WHY: The MySQL fixture creates an empty database from the preferred journal
            // mapping. No second registration or manually issued DDL may mask a missing differ.
            Assert.True(
                host
                    .Graph<Membership>()
                    .InGraph("graph")
                    .Structural()
                    .Mutations()
                    .HasMappedChangeJournal);
        }

        await SeedAsync(host, cancellationToken);
    }

    private static async Task MigrateAsync(
        NativeContext host,
        CancellationToken cancellationToken
    )
    {
        var builder = new MigrationBuilder("Doka.EntityFrameworkCore.MySql");
        builder.InstallGraphJournal(Definition(host));

        foreach (var operation in builder.Operations)
        {
            var sql = (SqlOperation)operation;
            await host.Database.ExecuteSqlRawAsync(sql.Sql, cancellationToken);
        }
    }

    private static async Task SeedAsync(
        NativeContext host,
        CancellationToken cancellationToken,
        string edgeTable = "Link"
    )
    {
        await host.Database.ExecuteSqlRawAsync("INSERT INTO `Inventory` (`Id`) VALUES ('graph')", cancellationToken);
        await host.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO `Member` (`Inventory`, `Id`)
            VALUES ('graph','A'),('graph','B'),('graph','C'),('graph','D'),('graph','E'),('graph','F')
            """,
            cancellationToken);

        var edges = $"""
            INSERT INTO `{edgeTable}` (`Inventory`, `Source`, `Target`)
            VALUES ('graph','a','b'),('graph','b','c'),('graph','d','e')
            """;

        await host.Database.ExecuteSqlRawAsync(edges, cancellationToken);
    }

    private static void Configure(
        ModelBuilder model
    )
    {
        model
            .Entity<Inventory>()
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<Member>()
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.Inventory,
                row.Id,
            });

        model
            .Entity<Link>()
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.Inventory,
                row.Source,
                row.Target,
            });

        foreach (var entity in model.Model.GetEntityTypes())
        {
            foreach (var property in entity.GetProperties())
            {
                property.SetMaxLength(64);
                property.SetCollation("utf8mb4_unicode_ci");
            }
        }

        model.HasGraph<Membership>(graph =>
        {
            graph
                .HasIdentity("test.journal.membership")
                .IsDirected()
                .AllowSelfEdges();

            graph.Instances<Inventory>(role => role.HasGraphKey(row => row.Id));
            graph.Nodes<Member>(role => role
                .HasGraphKey(row => row.Inventory)
                .HasNodeKey(row => row.Id));

            graph.Edges<Link>(role => role
                .HasGraphKey(row => row.Inventory)
                .HasSource(row => row.Source)
                .HasTarget(row => row.Target));
        });
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class Membership : GraphAccess<string, string>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class Inventory
    {
        public required string Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class Member
    {
        // WHY: EF derives the Inventory table and column from these names, which the raw test SQL uses.
        // ReSharper disable once MemberHidesStaticFromOuterClass
        public required string Inventory { get; set; }
        public required string Id { get; set; }
    }

    private sealed class Link
    {
        // WHY: EF derives the Inventory table and column from these names, which the raw test SQL uses.
        // ReSharper disable once MemberHidesStaticFromOuterClass
        public string Inventory { get; init; } = "graph";
        public required string Source { get; init; }
        public required string Target { get; init; }
        public string? Note { get; init; }
    }
}
