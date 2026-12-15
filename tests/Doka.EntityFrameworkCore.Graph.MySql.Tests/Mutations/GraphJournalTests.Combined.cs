namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphJournalTests
{
    /// <summary>Exercises one verified batch and a group spanning two Host saves.</summary>
    public static TheoryData<string, bool> CombinedGroups
    {
        get
        {
            var groups = new TheoryData<string, bool>();
            foreach (var target in MariaDbTarget.Selected())
            {
                groups.Add(target.Alias, false);
                groups.Add(target.Alias, true);
            }

            return groups;
        }
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(CombinedGroups))]
    public async Task ReadAllAsync_LargeGroup_PreservesAllSetsAndCombinesQualifiedReads(
        string target,
        bool twoSaves
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await InstallAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        await host.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO `Member` (`Inventory`, `Id`) VALUES
                ('graph','G'),('graph','H'),('graph','I'),('graph','J'),('graph','K'),
                ('graph','L'),('graph','M'),('graph','N'),('graph','O')
            """,
            cancellationToken);

        string[] targets = ["G", "H", "I", "J", "K", "L", "M", "N", "O"];
        AddFanOutLinks(host, targets, twoSaves);
        GraphMutationSnapshot<string, string, SimpleEdgeKey<string>>? snapshot = null;
        using var observation = database.Probe.Observe();

        var readStart = 0;
        var readEnd = 0;

        // Act
        var receipt = await Capture(host)
            .ExecuteAsync(
                async (_, writeCancellationToken) =>
                {
                    await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, writeCancellationToken);
                    if (twoSaves)
                    {
                        host.ChangeTracker.Clear();
                        host.Add(
                            new Link
                            {
                                Source = "f",
                                Target = "O",
                            });

                        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, writeCancellationToken);
                    }
                },
                async (effects, readCancellationToken) =>
                {
                    readStart = database.Probe.Commands.Count;
                    snapshot = await effects.ReadAllAsync(readCancellationToken);
                    readEnd = database.Probe.Commands.Count;
                },
                cancellationToken);

        // Assert
        Assert.NotNull(snapshot);
        Assert.Equal(receipt, snapshot.Receipt);
        Assert.NotNull(snapshot.Added);
        Assert.NotNull(snapshot.Removed);
        Assert.NotNull(snapshot.DirectEdges);
        Assert.Empty(snapshot.Removed);
        Assert.Equal(
            targets,
            snapshot
                .Added
                .Select(pair => pair.Target.Key)
                .Order(StringComparer.Ordinal));

        Assert.Equal(
            targets,
            snapshot
                .DirectEdges
                .Select(change => change.Edge.Target)
                .Order(StringComparer.Ordinal));

        Assert.All(snapshot.Added, pair => Assert.Equal("F", pair.Source.Key));
        Assert.All(snapshot.DirectEdges, change => Assert.Equal("F", change.Edge.Source));
        Assert.Equal(0, database.Probe.OpenReaders);
        if (database.Target.IsMariaDb)
        {
            Assert.Equal(1, readEnd - readStart);
        }

        if (database.Target.IsMariaDb && twoSaves)
        {
            Assert.Single(
                database.Probe.Commands,
                command => command.Sql.StartsWith("SELECT O0, K0 FROM", StringComparison.Ordinal)
                    && command.Sql.Contains(
                        "SELECT EffectOperation, EffectKind, Kind, S0, T0",
                        StringComparison.Ordinal));
        }
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task ReadAllAsync_DirectOnly_DistinguishesOmittedSetsAndRejectsLateReads(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await InstallAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        GraphMutationEffects<string, string, SimpleEdgeKey<string>>? borrowed = null;
        GraphMutationSnapshot<string, string, SimpleEdgeKey<string>>? snapshot = null;

        // Act
        await host
            .Graph<Membership>()
            .InGraph("graph")
            .Structural()
            .Mutations()
            .WithDirectChanges()
            .ExecuteAsync(
                async (writer, writeCancellationToken) =>
                {
                    await writer.AddEdgeAsync("b", "a", writeCancellationToken);
                },
                async (effects, readCancellationToken) =>
                {
                    borrowed = effects;
                    snapshot = await effects.ReadAllAsync(readCancellationToken);
                },
                cancellationToken);

        var expiredReadFailure = await Record.ExceptionAsync(() => borrowed!.ReadAllAsync(cancellationToken));

        // Assert
        Assert.NotNull(snapshot);
        Assert.Null(snapshot.Added);
        Assert.Null(snapshot.Removed);
        Assert.NotNull(snapshot.DirectEdges);
        var edge = Assert.Single(snapshot.DirectEdges);
        Assert.Equal("B", edge.Edge.Source);
        Assert.Equal("A", edge.Edge.Target);
        Assert.NotNull(borrowed);
        var error = Assert.IsType<GraphException>(expiredReadFailure);
        Assert.Equal(GraphErrorCode.LifetimeExpired, error.Code);
    }

    private static void AddFanOutLinks(
        DbContext host,
        string[] targets,
        bool twoSaves
    )
    {
        foreach (var member in targets)
        {
            if (twoSaves && member == "O")
            {
                continue;
            }

            host.Add(
                new Link
                {
                    Source = "f",
                    Target = member,
                });
        }
    }
}
