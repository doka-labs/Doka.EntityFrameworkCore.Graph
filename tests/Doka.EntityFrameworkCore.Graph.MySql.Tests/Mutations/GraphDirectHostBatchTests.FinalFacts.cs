namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphDirectHostBatchTests
{
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task ExecuteAsync_OldReadViewAndUntrackedBridge_UsesCurrentFinalPrincipals(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await using var outsider = database.CreateContext();
        await PrepareAsync(outsider, 4, cancellationToken);
        await host.Database.OpenConnectionAsync(cancellationToken);
        await MySqlTestSessionFacts.ApplySnapshotProfileAsync(host, false, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var initial = await host
            .Set<Link>()
            .CountAsync(cancellationToken);

        outsider.Add(
            new Link
            {
                Source = "member0",
                Target = "member1",
            });

        await outsider.SaveChangesAsync(cancellationToken);
        var snapshot = await host
            .Set<Link>()
            .CountAsync(cancellationToken);

        var writer = host
            .Graph<Membership>()
            .InGraph("inventory")
            .Structural()
            .Mutations();

        var request = writer
            .ReachabilityDelta()
            .Structural()
            .IncludingCyclicSelfPairs();

        List<GraphReachabilityChange<string, string>> added = [];
        List<GraphReachabilityChange<string, string>> removed = [];

        // Act
        await writer
            .WithReachabilityDelta(request)
            .ExecuteAsync(
                async (_, writeToken) =>
                {
                    await host.Database.ExecuteSqlRawAsync(
                        """
                        INSERT INTO `Link` (`Inventory`, `Source`, `Target`, `Payload`)
                        VALUES ('inventory', 'MEMBER1', 'member2', 'untracked')
                        """,
                        writeToken);
                },
                async (effects, readToken) =>
                {
                    added = await effects.Reachability!.Added.ToListAsync(readToken);
                    removed = await effects.Reachability.Removed.ToListAsync(readToken);
                },
                cancellationToken);

        // Assert
        Assert.Equal(0, initial);
        Assert.Equal(initial, snapshot);
        Assert.Equal(
            [("Member0", "Member2"), ("Member1", "Member2")],
            added
                .Select(change => (change.Source.Key, change.Target.Key))
                .Order());

        Assert.Empty(removed);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task ExecuteAsync_MissingFinalDestination_RejectsBeforeEffectsAndRollsBack(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        await PrepareAsync(host, 2, cancellationToken);
        var writer = host
            .Graph<Membership>()
            .InGraph("inventory")
            .Structural()
            .Mutations();

        var request = writer
            .ReachabilityDelta()
            .Structural();

        var consumed = false;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
            await writer
                .WithReachabilityDelta(request)
                .ExecuteAsync(
                    async (_, writeToken) =>
                    {
                        await host.Database.ExecuteSqlRawAsync("SET SESSION foreign_key_checks = 0", writeToken);

                        try
                        {
                            await host.Database.ExecuteSqlRawAsync(
                                """
                                INSERT INTO `Link` (`Inventory`, `Source`, `Target`, `Payload`)
                                VALUES ('inventory', 'member0', 'absent', 'untracked')
                                """,
                                writeToken);
                        }
                        finally
                        {
                            // WHY: Restore session integrity checks even after cancellation of the injected write.
                            await host.Database.ExecuteSqlRawAsync(
                                "SET SESSION foreign_key_checks = 1",
                                CancellationToken.None);
                        }
                    },
                    (_, _) =>
                    {
                        consumed = true;

                        return Task.CompletedTask;
                    },
                    cancellationToken));

        var stored = await host
            .Set<Link>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.False(consumed);
        Assert.Equal(
            GraphQueryFailureReason.EndpointIntegrityViolation,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.Equal(0, stored);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
