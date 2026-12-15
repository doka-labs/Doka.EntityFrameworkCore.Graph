namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphPairGuardConcurrencyTests
{
    /// <summary>Exercises existing rows, insertions beside a row and insertions into an empty scope.</summary>
    public static TheoryData<string, bool, bool> ScopeCases
    {
        get
        {
            var cases = new TheoryData<string, bool, bool>();

            foreach (var target in MariaDbTarget.Selected())
            {
                cases.Add(target.Alias, true, true);
                cases.Add(target.Alias, true, false);
                cases.Add(target.Alias, false, false);
            }

            return cases;
        }
    }

    [Theory]
    [MemberData(nameof(ScopeCases))]
    public async Task ExecuteAsync_PhysicalScope_BlocksConcurrentOriginalWrites(
        string target,
        bool populated,
        bool update
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            GraphLocalEdgeMutationTests.Configure,
            false,
            false,
            cancellationToken);

        await using var host = database.CreateContext();
        await using var writer = database.CreateContext();
        await using var observer = Observer(database);
        await GraphLocalEdgeMutationTests.SeedAsync(host, cancellationToken);

        if (populated)
        {
            await GraphLocalEdgeMutationTests.SeedOriginalAsync(host, cancellationToken);
        }

        await OpenAsync(host, cancellationToken);
        await writer.Database.OpenConnectionAsync(cancellationToken);

        // WHY: Isolate the edge gap. An endpoint FK check would wait on the node range first
        // and could conceal a missing edge lock. Only the competing raw writer bypasses FK checks.
        await writer.Database.ExecuteSqlRawAsync("SET SESSION foreign_key_checks = 0", cancellationToken);
        await WriterReadBasisFixture.OpenOwnedSessionAsync(observer, WriterSnapshotProfile.Default, cancellationToken);
        await using var holding = await host.Database.BeginTransactionAsync(cancellationToken);
        await using var writing = await writer.Database.BeginTransactionAsync(cancellationToken);
        var holder = Assert.IsType<MySqlConnection>(host.Database.GetDbConnection())
            .ServerThread;

        var waiter = Assert.IsType<MySqlConnection>(writer.Database.GetDbConnection())
            .ServerThread;

        var mutations = host
            .Graph<GraphLocalEdgeMutationTests.LocalGraph>()
            .InGraph(7L)
            .Mutations();

        using var observation = database.Probe.Observe();
        Task<int>? pending = null;
        Exception? failure = null;
        WriterLockWaitObservation? blocked = null;

        // Act
        try
        {
            await mutations
                .WithDirectChanges()
                .ExecuteAsync(
                    static (_, _) => Task.CompletedTask,
                    static (_, _) => Task.CompletedTask,
                    cancellationToken);

            pending = update
                ? writer.Database.ExecuteSqlRawAsync(
                    "UPDATE `NativeEdges` SET `Payload` = 'changed' WHERE `GraphId` = 7",
                    cancellationToken)
                : writer.Database.ExecuteSqlRawAsync(
                    """
                    INSERT INTO `NativeEdges` (`GraphId`,`FromId`,`ToId`,`TenantId`,`Enabled`,`Payload`)
                    VALUES (7,1,3,0,1,'inserted')
                    """,
                    cancellationToken);

            blocked = await WriterReadBasisFixture.WaitForLockAsync(
                observer,
                pending,
                waiter,
                holder,
                cancellationToken);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        GraphReadCleanup.Throw(await FinishWaitAsync(holding, writing, pending, failure));

        // Assert
        var wait = Assert.IsType<WriterLockWaitObservation>(blocked);
        Assert.Contains("NativeEdges", wait.Blocking.Table, StringComparison.Ordinal);
        Assert.Equal(
            database.Target.IsMariaDb,
            database.Probe.Commands.Any(command => command.Sql.StartsWith(
                "SELECT COUNT(*) FROM `NativeEdges` FORCE INDEX",
                StringComparison.Ordinal)));
    }
}
