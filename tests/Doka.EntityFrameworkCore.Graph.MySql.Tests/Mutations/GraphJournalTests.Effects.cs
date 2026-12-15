namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphJournalTests
{
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task AddEdgeAsync_BufferedEffects_PreservesNativeCompositionAndLifetime(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await InstallAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        GraphEffectSet<GraphDirectEdgeChange<string, string, SimpleEdgeKey<string>>>? effects = null;
        long count = -1;
        var beforeComposition = 0;
        List<string>? selected = null;
        List<string>? projected = null;
        using var observation = database.Probe.Observe();

        // Act
        await Capture(host)
            .AddEdgeAsync(
                "b",
                "a",
                async (changes, readCancellationToken) =>
                {
                    effects = changes.DirectEdges!;
                    count = await effects.LongCountAsync(readCancellationToken);
                    beforeComposition = database.Probe.Commands.Count;
                    selected = await effects
                        .Where(change => change.Edge.Source == "b")
                        .Select(change => change.Edge.Target)
                        .ToListAsync(readCancellationToken);

                    projected = await effects
                        .Select(change => change.Edge.Source)
                        .ToListAsync(readCancellationToken);
                },
                cancellationToken);

        var compositionCommands = database
            .Probe
            .Commands
            .Skip(beforeComposition)
            .ToList();

        var expiredCountFailure = await Record.ExceptionAsync(() => effects!.LongCountAsync(cancellationToken));

        // Assert
        Assert.Equal(1, count);
        Assert.Equal(["A"], selected);
        Assert.Equal(["B"], projected);
        Assert.Single(
            compositionCommands,
            command => command.Sql.Contains("CREATE TEMPORARY TABLE", StringComparison.Ordinal)
                && command.Sql.Contains("EffectOperation", StringComparison.Ordinal));

        var failure = Assert.IsType<GraphException>(expiredCountFailure);
        Assert.Equal(GraphErrorCode.LifetimeExpired, failure.Code);
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(MariaDbTargets))]
    public async Task AddEdgeAsync_TransitiveShortcut_ReportsDirectEffectWithoutReachabilityReads(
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
            .AddEdgeAsync("a", "c", result.ReadAsync, cancellationToken);

        // Assert
        AssertCaptured(database);
        Assert.Equal(1, result.Direct);
        Assert.Empty(result.Added);
        Assert.Empty(result.Removed);
        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql.Contains("EffectOperation", StringComparison.Ordinal)
                || command.Sql.StartsWith("SELECT VERSION(), DATABASE()", StringComparison.Ordinal));

        Assert.Contains(
            database.Probe.Commands,
            command => command.Sql.StartsWith(
                "SELECT @@in_transaction, DATABASE(), VERSION()",
                StringComparison.Ordinal));
    }
}
