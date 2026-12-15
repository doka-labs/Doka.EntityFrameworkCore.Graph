namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphDirectHostBatchTests
{
    /// <summary>Exercises the retained reference limit independently of the text limit.</summary>
    public static TheoryData<string, int, bool> OwnedSizes
    {
        get
        {
            var sizes = new TheoryData<string, int, bool>();
            foreach (var target in MariaDbTarget.Selected())
            {
                sizes.Add(target.Alias, 2048, false);
                sizes.Add(target.Alias, 2049, true);
            }

            return sizes;
        }
    }

    [Theory]
    [MemberData(nameof(Targets))]
    public async Task ExecuteAsync_VerifiedBatch_ComposesOnceAfterPlainReads(
        string target
    )
    {
        // Arrange
        const int count = 257;
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await PrepareAsync(host, count, cancellationToken);
        AddLinks(host, count, false);
        var writer = host
            .Graph<Membership>()
            .InGraph("inventory")
            .Structural()
            .Mutations();

        var request = writer
            .ReachabilityDelta()
            .Structural()
            .IncludingCyclicSelfPairs();

        List<GraphDirectEdgeChange<string, string, SimpleEdgeKey<string>>> changes = [];
        List<string> selected = [];
        long total = 0;
        var beforeComposition = 0;
        using var observation = database.Probe.Observe();

        // Act
        await writer
            .WithReachabilityDelta(request)
            .WithDirectChanges()
            .ExecuteAsync(
                async (_, writeCancellationToken) =>
                {
                    await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, writeCancellationToken);
                },
                async (effects, readCancellationToken) =>
                {
                    var direct = effects.DirectEdges!;
                    total = await direct.LongCountAsync(readCancellationToken);
                    changes = await direct.ToListAsync(readCancellationToken);
                    beforeComposition = database.Probe.Commands.Count;
                    selected = await direct
                        .Where(change => change.Edge.Target == "member256")
                        .Select(change => change.Edge.Target)
                        .ToListAsync(readCancellationToken);
                },
                cancellationToken);

        // Assert
        Assert.Equal(count, total);
        AssertPublishedLinks(changes, count, false);
        Assert.Equal(["Member256"], selected);
        var commands = database.Probe.Commands;
        Assert.DoesNotContain(commands.Take(beforeComposition), IsDirectInsert);
        Assert.Equal(
            3,
            commands
                .Skip(beforeComposition)
                .Count(IsDirectInsert));

        Assert.DoesNotContain(
            commands,
            command => command.Sql.Contains("@literal0 <=> @literal1", StringComparison.Ordinal));

        if (database.Target.IsMariaDb)
        {
            Assert.Contains(
                commands,
                command => command.Sql.StartsWith("SELECT @@in_transaction, DATABASE();", StringComparison.Ordinal)
                    && command.Sql.Contains("information_schema.COLUMNS", StringComparison.Ordinal));
        }

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(Targets))]
    public async Task ExecuteAsync_SecondHostSave_PreservesTheFirstBatchAndTheFollowingRemoval(
        string target
    )
    {
        // Arrange
        const int count = 129;
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await PrepareAsync(host, count, cancellationToken);
        AddLinks(host, count, false);
        var writer = host
            .Graph<Membership>()
            .InGraph("INVENTORY")
            .Structural()
            .Mutations();

        var request = writer
            .ReachabilityDelta()
            .Structural()
            .IncludingCyclicSelfPairs();

        GraphMutationSnapshot<string, string, SimpleEdgeKey<string>>? snapshot = null;

        // Act
        await writer
            .WithReachabilityDelta(request)
            .WithDirectChanges()
            .ExecuteAsync(
                async (_, writeCancellationToken) =>
                {
                    await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, writeCancellationToken);
                    host.ChangeTracker.Clear();
                    var removed = await host
                        .Set<Link>()
                        .SingleAsync(row => row.Target == "member1", writeCancellationToken);

                    host.Remove(removed);
                    await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, writeCancellationToken);
                },
                async (effects, readCancellationToken) =>
                {
                    snapshot = await effects.ReadAllAsync(readCancellationToken);
                },
                cancellationToken);

        // Assert
        Assert.NotNull(snapshot);
        Assert.NotNull(snapshot.DirectEdges);
        Assert.Equal(count + 1, snapshot.DirectEdges.Count);
        AssertPublishedLinks(
            snapshot
                .DirectEdges
                .Take(count)
                .ToList(),
            count,
            false);

        var last = snapshot.DirectEdges[^1];

        Assert.Equal(GraphDirectEdgeChangeKind.Removed, last.Kind);
        Assert.Equal("Member1", last.Edge.Target);
        Assert.Equal(count - 1, snapshot.Added!.Count);
        Assert.Empty(snapshot.Removed!);
    }

    [Theory(Explicit = true)]
    [MemberData(nameof(OwnedSizes))]
    public async Task ExecuteAsync_OwnedPairBoundary_PreservesAllChangesAndBoundsRetention(
        string target,
        int count,
        bool staged
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var keys = Enumerable
            .Range(0, count)
            .Select(index => "M" + index.ToString(CultureInfo.InvariantCulture))
            .ToArray();

        host.Add(new Inventory { Id = "inventory" });
        host.AddRange(keys.Select(key => new Member { Id = key }));
        await host.SaveChangesAsync(cancellationToken);
        host.ChangeTracker.Clear();
        host.AddRange(
            keys.Select(key => new Link
            {
                Source = "m0",
                Target = key,
            }));

        var writer = host
            .Graph<Membership>()
            .InGraph("inventory")
            .Structural()
            .Mutations();

        var request = writer
            .ReachabilityDelta()
            .Structural()
            .IncludingCyclicSelfPairs();

        GraphMutationSnapshot<string, string, SimpleEdgeKey<string>>? snapshot = null;
        using var observation = database.Probe.Observe();

        // Act
        await writer
            .WithReachabilityDelta(request)
            .WithDirectChanges()
            .ExecuteAsync(
                async (_, writeCancellationToken) =>
                {
                    await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, writeCancellationToken);
                },
                async (effects, readCancellationToken) =>
                {
                    snapshot = await effects.ReadAllAsync(readCancellationToken);
                },
                cancellationToken);

        // Assert
        Assert.NotNull(snapshot);
        Assert.NotNull(snapshot.DirectEdges);
        Assert.Equal(
            keys.Order(StringComparer.Ordinal),
            snapshot
                .DirectEdges
                .Select(change => change.Edge.Target)
                .Order(StringComparer.Ordinal));

        Assert.All(snapshot.DirectEdges, change => Assert.Equal("M0", change.Edge.Source));
        Assert.Equal(count, snapshot.Added!.Count);
        Assert.Empty(snapshot.Removed!);
        Assert.Equal(staged, database.Probe.Commands.Any(IsDirectInsert));
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    private static bool IsDirectInsert(
        NativeCommandObservation command
    ) => command.Sql.StartsWith("INSERT INTO", StringComparison.Ordinal)
        && command.Sql.Contains("`EffectOperation`", StringComparison.Ordinal)
        && command.Sql.Contains("VALUES", StringComparison.Ordinal);
}
