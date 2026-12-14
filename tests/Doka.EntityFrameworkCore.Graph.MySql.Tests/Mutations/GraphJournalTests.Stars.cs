namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphJournalTests
{
    /// <summary>Pairs both endpoint orientations with insertions and deletions.</summary>
    public static TheoryData<string, bool, bool> StarTargets
    {
        get
        {
            var targets = new TheoryData<string, bool, bool>();
            foreach (var target in MariaDbTarget.Selected())
            {
                targets.Add(target.Alias, true, true);
                targets.Add(target.Alias, true, false);
                targets.Add(target.Alias, false, true);
                targets.Add(target.Alias, false, false);
            }

            return targets;
        }
    }

    [Theory]
    [MemberData(nameof(StarTargets))]
    public async Task ExecuteAsync_MonotoneStar_SubtractsExistingAlternativesInBothDirections(
        string target,
        bool outgoing,
        bool remove
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await InstallAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);

        // WHY: A -> B -> C always exists. The shortcut A -> C is a direct change
        // but cannot change reachability. D -> E extends the outgoing star by one hop.
        var shortcut = new Link
        {
            Source = "a",
            Target = "c",
        };

        var other = outgoing
            ? new Link
            {
                Source = "A",
                Target = "d",
            }
            : new Link
            {
                Source = "d",
                Target = "C",
            };

        host.AddRange(shortcut, other);
        if (remove)
        {
            await host.SaveChangesAsync(cancellationToken);
            host.RemoveRange(shortcut, other);
        }

        (string, string)[] expected = outgoing
            ? [("A", "D"), ("A", "E")]
            : [("D", "C")];

        var result = new Result();
        using var observation = database.Probe.Observe();

        // Act
        await Capture(host)
            .ExecuteAsync(
                async (_, writeCancellationToken) =>
                {
                    await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, writeCancellationToken);
                },
                result.ReadAsync,
                cancellationToken);

        // Assert
        AssertCaptured(database);
        Assert.Equal(2, result.Direct);
        Assert.Equal(
            expected,
            remove
                ? result.Removed
                : result.Added);

        Assert.Empty(
            remove
                ? result.Added
                : result.Removed);

        if (database.Target.IsMariaDb)
        {
            Assert.Contains(
                database.Probe.Commands,
                command => command.Sql.Contains("AS origin", StringComparison.Ordinal)
                    && command.Sql.Contains("AS target", StringComparison.Ordinal));

            Assert.DoesNotContain(
                database.Probe.Commands,
                command => command.Sql.Contains("side - 3 AS EffectKind", StringComparison.Ordinal));
        }
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(MariaDbTargets))]
    public async Task ExecuteAsync_InlineCycles_PreservesNativeFilteringAfterOwnedReads(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await InstallAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        GraphMutationSnapshot<string, string, SimpleEdgeKey<string>>? snapshot = null;
        List<string>? destinations = null;
        using var observation = database.Probe.Observe();

        // Act
        await Capture(host)
            .AddEdgeAsync(
                "b",
                "a",
                async (changes, readCancellationToken) =>
                {
                    snapshot = await changes.ReadAllAsync(readCancellationToken);
                    destinations = await changes.Reachability!
                        .Added
                        .Where(pair => pair.Source.Key == "b")
                        .Select(pair => pair.Target.Key)
                        .ToListAsync(readCancellationToken);
                },
                cancellationToken);

        // Assert
        Assert.NotNull(snapshot);
        Assert.Equal(3, snapshot.Added!.Count);
        Assert.Empty(snapshot.Removed!);
        Assert.Single(snapshot.DirectEdges!);
        Assert.NotNull(destinations);
        Assert.Equal(["A", "B"], destinations.Order());
        Assert.Single(
            database.Probe.Commands,
            command => command.Sql.Contains("side - 3 AS EffectKind", StringComparison.Ordinal));
    }
}
