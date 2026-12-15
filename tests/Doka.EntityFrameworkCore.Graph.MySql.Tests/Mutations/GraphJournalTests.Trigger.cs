namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphJournalTests
{
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task ExecuteAsync_MultipleMovesOfOneEdge_OnlyPublishesFirstAndFinalMembership(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await InstallAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var result = new Result();
        long captures = 0;

        // Act
        await Capture(host)
            .ExecuteAsync(
                async (_, writeCancellationToken) =>
                {
                    captures = await CapturesAsync(host, writeCancellationToken);

                    // WHY: The first update touches the same native pair on both sides. The
                    // intermediate edge to D transiently adds E as a reachable node as well.
                    await host.Database.ExecuteSqlRawAsync(
                        """
                        UPDATE Link SET Target = 'C' WHERE Source = 'B';
                        UPDATE Link SET Target = 'D' WHERE Source = 'B';
                        UPDATE Link SET Target = 'F' WHERE Source = 'B';
                        """,
                        writeCancellationToken);
                },
                result.ReadAsync,
                cancellationToken);

        // Assert
        Assert.Equal(1, captures);
        Assert.Equal([("A", "F"), ("B", "F")], result.Added);
        Assert.Equal([("A", "C"), ("B", "C")], result.Removed);
        Assert.Equal(0, result.Direct);
    }

    [Fact]
    public void InstallSql_CurrentRevision_AppendsSingleRowsWithoutBulkAllocation()
    {
        // Arrange
        const string append = "new_target) VALUES (CONNECTION_ID(),";

        // Act
        var triggers = s_definition
            .InstallSql
            .Where(statement => statement.StartsWith("CREATE TRIGGER ", StringComparison.Ordinal))
            .ToArray();

        // Assert
        Assert.Equal(9, triggers.Length);
        Assert.All(triggers, statement => Assert.Contains(append, statement, StringComparison.Ordinal));
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task ExecuteAsync_EnrolledWriterTouchesAnotherScope_OnlyCapturesRegisteredRows(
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
            "INSERT INTO doka_graph_capture (owner_id, inventory) VALUES (CONNECTION_ID(), 'GRAPH')",
            cancellationToken);

        // Act
        await host.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO Inventory (Id) VALUES ('other');
            INSERT INTO Member (Inventory, Id) VALUES ('other','A'),('other','B');
            INSERT INTO Link (Inventory, Source, Target) VALUES ('other','A','B'),('graph','B','A');
            UPDATE Link SET Note='other' WHERE Inventory='other';
            DELETE FROM Link WHERE Inventory='other';
            DELETE FROM Member WHERE Inventory='other';
            DELETE FROM Inventory WHERE Id='other';
            """,
            cancellationToken);

        var events = await host
            .Database
            .SqlQueryRaw<string>("SELECT CONCAT(kind, new_source, new_target) AS Value FROM doka_graph_changes")
            .ToArrayAsync(cancellationToken);

        // Assert
        Assert.Equal(["EBA"], events);
    }

    [Fact]
    public void InstallSql_UnversionedSnapshot_PreservesOriginalEdgeTriggerFingerprints()
    {
        // Arrange
        var legacy = MySqlGraphJournalDefinition.Parse(
            "Inventory|Id|Resource|Inventory|Key|Edges|Inventory|Group|Member");

        var current = new MySqlGraphJournalDefinition(
            "Inventory",
            "Id",
            "Resource",
            "Inventory",
            "Key",
            "Edges",
            "Inventory",
            "Group",
            "Member");

        // Act
        var statements = string.Join(
            '\n',
            legacy.InstallSql.Where(command => command.StartsWith(
                "CREATE TRIGGER doka_graph_E_",
                StringComparison.Ordinal)));

        var digest = Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes(statements)));

        // Assert
        // WHY: Use a fixed digest of the original three migration commands so a shared formatting
        // change cannot silently invalidate the catalog proof for already installed triggers.
        Assert.Equal("0f7ae3f25f813cc0d33cc111af408203cbd7542aa6ed97e01f41b30c3be781a0", digest);
        Assert.NotEqual(legacy.InstallSql, current.InstallSql);
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(MariaDbTargets))]
    public async Task ExecuteAsync_UnversionedTriggers_AdmitsExistingInstallation(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        var legacy = MySqlGraphJournalDefinition.Parse("Inventory|Id|Member|Inventory|Id|Link|Inventory|Source|Target");

        foreach (var statement in legacy.InstallSql)
        {
            await host.Database.ExecuteSqlRawAsync(statement, cancellationToken);
        }

        await SeedAsync(host, cancellationToken);
        host.EnableGraphJournal(s_definition);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var result = new Result();
        long captures = -1;

        // Act
        await Capture(host)
            .ExecuteAsync(
                async (_, writeCancellationToken) => captures = await CapturesAsync(host, writeCancellationToken),
                result.ReadAsync,
                cancellationToken);

        var journalRows = await JournalRowsAsync(host, cancellationToken);

        // Assert
        Assert.Equal(1, captures);
        Assert.Equal(0, journalRows);
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task Update_ScopeChanges_PreservesOnlyMatchingImages(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await InstallAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        await host.Database.ExecuteSqlRawAsync("INSERT INTO Inventory VALUES ('other')", cancellationToken);
        await host.Database.ExecuteSqlRawAsync(
            "INSERT INTO Member (Inventory, Id) VALUES ('other','A'),('other','B')",
            cancellationToken);

        await host.Database.ExecuteSqlRawAsync(
            "INSERT INTO doka_graph_capture (owner_id, inventory) VALUES (CONNECTION_ID(), 'graph')",
            cancellationToken);

        // Act
        await host.Database.ExecuteSqlRawAsync("UPDATE Link SET Inventory='other' WHERE Source='a'", cancellationToken);
        await host.Database.ExecuteSqlRawAsync("UPDATE Link SET Inventory='GRAPH' WHERE Source='a'", cancellationToken);
        await host.Database.ExecuteSqlRawAsync("UPDATE Link SET Inventory='graph' WHERE Source='a'", cancellationToken);
        var images = await host
            .Database
            .SqlQueryRaw<string>(
                """
                SELECT CONCAT(IFNULL(old_source,'-'), IFNULL(old_target,'-'),
                              IFNULL(new_source,'-'), IFNULL(new_target,'-')) AS Value
                FROM doka_graph_changes ORDER BY id
                """)
            .ToArrayAsync(cancellationToken);

        // Assert
        Assert.Equal(["ab--", "--ab", "abab"], images);
    }
}
