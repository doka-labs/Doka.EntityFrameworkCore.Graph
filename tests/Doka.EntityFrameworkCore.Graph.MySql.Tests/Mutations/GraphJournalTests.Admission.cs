namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphJournalTests
{
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(MariaDbTargets))]
    public async Task AddEdgeAsync_JournalRangeAdmission_SamplesActivityWithLockedInventory(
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
        using var observation = database.Probe.Observe();

        // Act
        await Capture(host)
            .AddEdgeAsync("b", "a", result.ReadAsync, cancellationToken);

        // Assert
        Assert.Equal([("A", "A"), ("B", "A"), ("B", "B")], result.Added);
        var commands = database
            .Probe
            .Commands
            .Select(command => command.Sql)
            .ToList();

        var admission = commands.FindIndex(sql => sql.Contains("doka_graph_changes j", StringComparison.Ordinal));

        Assert.True(admission >= 0);
        var inventory = commands[admission + 1];

        Assert.StartsWith("SELECT @@in_transaction, DATABASE();", inventory, StringComparison.Ordinal);
        Assert.Contains("TABLE_NAME IN (@instanceTable, @nodeTable, @edgeTable)", inventory, StringComparison.Ordinal);
        Assert.Contains("information_schema.COLUMNS", inventory, StringComparison.Ordinal);

        // WHY: The group completion witness must still run after the Host callback.
        Assert.Contains("SELECT @@in_transaction, DATABASE()", commands.Skip(admission + 2));
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(MariaDbTargets))]
    public async Task ExecuteAsync_CombinedRangeAdmission_BlocksReentryThroughReaderDisposal(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var observed = await ObservationCase.CreateAsync(
            this,
            target,
            "SELECT @@in_transaction, DATABASE();",
            cancellationToken);

        // Act
        await Capture(observed.Host)
            .AddEdgeAsync("b", "a", observed.Result.ReadAsync, cancellationToken);

        // Assert
        AssertObservationRejected(observed.Interceptor);
    }
}
