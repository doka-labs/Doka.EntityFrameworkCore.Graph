namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphDirectHostBatchTests
{
    /// <summary>Gets the layouts that support a shared edge readback.</summary>
    public static TheoryData<string, bool> MixedLayouts
    {
        get
        {
            var targets = new TheoryData<string, bool>();

            foreach (var target in MariaDbTarget.Selected())
            {
                targets.Add(target.Alias, false);
                targets.Add(target.Alias, true);
            }

            return targets;
        }
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(MixedLayouts))]
    public async Task ExecuteAsync_InterleavedNodeAndEdgeAdditions_VerifiesEdgesInBoundedPages(
        string target,
        bool adjacency
    )
    {
        // Arrange
        const int count = 257;
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken, adjacency);
        await using var host = database.CreateContext();
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        await PrepareAsync(host, count, cancellationToken, adjacency);
        host.Add(new Member { Id = "NewGroup" });
        host.AddRange(
            Enumerable
                .Range(0, count)
                .Select(index => new Link
                {
                    Source = "NewGroup",
                    Target = Key(index),
                }));

        host.Add(new Member { Id = "NewMember" });
        host.Add(
            new Link
            {
                Source = "NewGroup",
                Target = "NewMember",
            });

        using var observation = database.Probe.Observe();
        var saves = 0;
        List<GraphDirectEdgeChange<string, string, SimpleEdgeKey<string>>> changes = [];

        // Act
        await host
            .Graph<Membership>()
            .InGraph("inventory")
            .Structural()
            .Mutations()
            .WithDirectChanges()
            .ExecuteAsync(
                async (_, writeCancellationToken) =>
                {
                    await host.SaveGraphHostChangesAsync(
                        currentCancellationToken =>
                        {
                            saves++;

                            return host.SaveChangesAsync(currentCancellationToken);
                        },
                        writeCancellationToken);
                },
                async (effects, readCancellationToken) =>
                    changes = await effects.DirectEdges!.ToListAsync(readCancellationToken),
                cancellationToken);

        // Assert
        Assert.Equal(1, saves);
        Assert.Equal(count + 1, changes.Count);
        Assert.All(changes, change => Assert.Equal(0, change.OperationIndex));
        Assert.All(changes, change => Assert.Equal("NewGroup", change.Edge.Source));
        Assert.Equal(
            Enumerable
                .Range(0, count)
                .Select(Key)
                .Append("NewMember")
                .Order(StringComparer.Ordinal),
            changes
                .Select(change => change.Edge.Target)
                .Order(StringComparer.Ordinal));

        var reads = database.Probe.Commands.Count(command =>
            command.Sql.StartsWith("SELECT", StringComparison.Ordinal));

        Assert.True(reads < count);
        Assert.Equal(
            adjacency
                ? 2
                : 3,
            database.Probe.Commands.Count(command =>
                command.Sql.StartsWith("SELECT q.i,", StringComparison.Ordinal)));

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task ExecuteAsync_MixedSaveWithAlteredLastEdge_RollsBackNodeAndEdges(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await host.Database.ExecuteSqlRawAsync(
            """
            CREATE TRIGGER `ChangeLink` BEFORE INSERT ON `Link` FOR EACH ROW
            SET NEW.`Payload` = IF(NEW.`Target` = 'Member128', 'changed', NEW.`Payload`)
            """,
            cancellationToken);

        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        await PrepareAsync(host, 129, cancellationToken);
        host.Add(new Member { Id = "NewGroup" });
        host.AddRange(
            Enumerable
                .Range(0, 129)
                .Select(index => new Link
                {
                    Source = "NewGroup",
                    Target = Key(index),
                }));

        // Act
        var failure = await Record.ExceptionAsync(() => PublishAsync(host, cancellationToken));
        var storedNodes = await host
            .Set<Member>()
            .CountAsync(cancellationToken);

        var storedEdges = await host
            .Set<Link>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.Equal(129, storedNodes);
        Assert.Equal(0, storedEdges);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task ExecuteAsync_MixedSaveWithRewrittenIndependentNode_RollsBackAllChanges(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();

        // WHY: An unrelated node has no incident edge. Foreign keys cannot detect this substitution.
        await host.Database.ExecuteSqlRawAsync(
            """
            CREATE TRIGGER ChangeMember BEFORE INSERT ON `Member` FOR EACH ROW
            SET NEW.Id = IF(NEW.Id = 'Independent', 'Substituted', NEW.Id)
            """,
            cancellationToken);

        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        await PrepareAsync(host, 129, cancellationToken);
        host.Add(new Member { Id = "NewGroup" });
        host.AddRange(
            Enumerable
                .Range(0, 129)
                .Select(index => new Link
                {
                    Source = "NewGroup",
                    Target = Key(index),
                }));

        host.Add(new Member { Id = "Independent" });
        var saves = 0;

        // Act
        var failure = await Record.ExceptionAsync(() => host
            .Graph<Membership>()
            .InGraph("inventory")
            .Structural()
            .Mutations()
            .WithDirectChanges()
            .ExecuteAsync(
                async (_, writeCancellationToken) =>
                {
                    // WHY: The awaited mutation or Host-save operation finishes its callback before this context is
                    // disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    await host.SaveGraphHostChangesAsync(
                        currentCancellationToken =>
                        {
                            saves++;

                            // WHY: The awaited mutation or Host-save operation finishes its callback before this context is
                            // disposed.
                            // ReSharper disable once AccessToDisposedClosure
                            return host.SaveChangesAsync(currentCancellationToken);
                        },
                        writeCancellationToken);
                },
                (_, _) => throw new InvalidOperationException("Unverified changes must never be published."),
                cancellationToken));

        var nodes = await host
            .Set<Member>()
            .CountAsync(cancellationToken);

        var edges = await host
            .Set<Link>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.IsType<GraphMutationRejectedException>(failure);
        Assert.Equal(1, saves);
        Assert.Equal(129, nodes);
        Assert.Equal(0, edges);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
