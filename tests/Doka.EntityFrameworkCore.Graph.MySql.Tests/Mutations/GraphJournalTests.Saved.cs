namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphJournalTests
{
    private const string SavedWalk = "doka_graph_changes";

    /// <summary>Gets the requests that the walk of a saved group cannot answer exactly.</summary>
    public static TheoryData<string, string> IneligibleSavedRequests
    {
        get
        {
            var data = new TheoryData<string, string>();

            foreach (var target in MariaDbTarget.Selected())
            {
                foreach (var request in (string[])["sources", "self-pairs", "transitions", "states"])
                {
                    data.Add(target.Alias, request);
                }
            }

            return data;
        }
    }

    /// <summary>
    /// A small save keeps its edge changes in memory; the delta must still contain every gained and lost path.
    /// </summary>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task SaveChangesAsync_FewChangesWithoutJournal_ReportsEveryGainedAndLostPath(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateUnmappedAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        ChangeTwoEdges(host);
        var result = new Result();
        using var observation = database.Probe.Observe();

        // Act
        await Capture(host)
            .SaveChangesAsync(host.SaveChangesAsync, result.ReadAsync, cancellationToken);

        // Assert
        Assert.Equal([("A", "A"), ("B", "A"), ("B", "B")], result.Added);
        Assert.Equal([("A", "C"), ("B", "C")], result.Removed);
        Assert.Equal(2, result.Direct);
        Assert.Contains(database.Probe.Commands, command => command.Sql.Contains(SavedWalk, StringComparison.Ordinal));
    }

    /// <summary>A request that the walk cannot answer exactly must take the complete comparison.</summary>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(IneligibleSavedRequests))]
    public async Task SaveChangesAsync_RequestTheWalkCannotAnswer_ReportsTheCompleteComparison(
        string target,
        string request
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateUnmappedAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        ChangeTwoEdges(host);
        var result = new Result();
        using var observation = database.Probe.Observe();

        // Act
        await Capture(
                host,
                delta => request switch
                {
                    "sources" => delta
                        .IncludingCyclicSelfPairs()
                        .Sources(node => node.Key != "F"),
                    "self-pairs" => delta.IncludingSelfPairs(),
                    "transitions" => delta
                        .IncludingCyclicSelfPairs()
                        .WithQueryOptions(new GraphQueryOptions { MaxExaminedTransitions = 10_000 }),
                    _ => delta
                        .IncludingCyclicSelfPairs()
                        .WithQueryOptions(new GraphQueryOptions { MaxRetainedSearchStates = 10_000 }),
                })
            .SaveChangesAsync(host.SaveChangesAsync, result.ReadAsync, cancellationToken);

        // Assert
        Assert.Equal(
            request == "self-pairs"
                ? [("B", "A")]
                : [("A", "A"), ("B", "A"), ("B", "B")],
            result.Added);

        Assert.Equal([("A", "C"), ("B", "C")], result.Removed);
        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql.Contains(SavedWalk, StringComparison.Ordinal));
    }

    /// <summary>A table name that the walk cannot write into a catalog literal must keep the complete comparison.</summary>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task SaveChangesAsync_EdgeTableNameOutsideTheCatalogLiterals_ReportsTheCompleteComparison(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model =>
            {
                Configure(model);
                model
                    .Entity<Link>()
                    .ToTable("Link-Edge");
            },
            false,
            false,
            cancellationToken);

        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken, "Link-Edge");
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        ChangeTwoEdges(host);
        var result = new Result();
        using var observation = database.Probe.Observe();

        // Act
        await Capture(host)
            .SaveChangesAsync(host.SaveChangesAsync, result.ReadAsync, cancellationToken);

        // Assert
        Assert.Equal([("A", "A"), ("B", "A"), ("B", "B")], result.Added);
        Assert.Equal([("A", "C"), ("B", "C")], result.Removed);
        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql.Contains(SavedWalk, StringComparison.Ordinal));
    }

    /// <summary>A delta with its own query limits must not reuse the temporary table of the direct changes.</summary>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task ExecuteAsync_DeltaWithQueryLimitsAndDirectChanges_ReportsBoth(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateUnmappedAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        ChangeTwoEdges(host);
        var result = new Result();

        // Act
        await Capture(
                host,
                static delta => delta
                    .IncludingCyclicSelfPairs()
                    .WithQueryOptions(new GraphQueryOptions { MaxExaminedTransitions = 10_000 }))
            .ExecuteAsync(
                (_, writeCancellationToken) => host.SaveGraphHostChangesAsync(
                    host.SaveChangesAsync,
                    writeCancellationToken),
                result.ReadAsync,
                cancellationToken);

        // Assert
        Assert.Equal([("A", "A"), ("B", "A"), ("B", "B")], result.Added);
        Assert.Equal([("A", "C"), ("B", "C")], result.Removed);
        Assert.Equal(2, result.Direct);
    }

    private static void ChangeTwoEdges(
        NativeContext host
    )
    {
        host.Add(
            new Link
            {
                Inventory = "graph",
                Source = "b",
                Target = "a",
            });

        host.Remove(
            new Link
            {
                Inventory = "graph",
                Source = "b",
                Target = "c",
            });
    }
}
