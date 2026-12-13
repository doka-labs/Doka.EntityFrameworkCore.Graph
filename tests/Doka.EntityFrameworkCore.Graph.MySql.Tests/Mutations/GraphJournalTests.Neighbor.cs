namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphJournalTests
{
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task ExecuteAsync_InsidePopulatedNeighbor_AllowsIndependentInsert(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await PrepareNeighborAsync(host, cancellationToken);
        await host.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO `Link` (`Inventory`, `Source`, `Target`)
            VALUES ('other','A','X'),('other','Z','Y')
            """,
            cancellationToken);

        // Act
        var observed = await InsertAcrossBoundaryAsync(database, host, cancellationToken);

        // Assert
        AssertCompleted(observed);
        Assert.Null(observed.Wait);
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task ExecuteAsync_FirstNeighborEdge_OnlyAllowsAnEdgeIndexWait(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await PrepareNeighborAsync(host, cancellationToken);

        // Act
        var observed = await InsertAcrossBoundaryAsync(database, host, cancellationToken);

        // Assert
        AssertCompleted(observed);

        // WHY: An empty neighbor can share an InnoDB end gap with the sink lookup. Do not require
        // contention, but reject waiting on a different instance's anchor or a node lock.
        if (observed.Wait is { } wait)
        {
            Assert.Contains("Link", wait.Blocking.Table, StringComparison.Ordinal);
            Assert.Equal("RECORD", wait.Blocking.Type);
            Assert.Equal("PRIMARY", wait.Blocking.Index);
            Assert.Equal("S", wait.Blocking.Mode);
        }
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task ExecuteAsync_IndependentCaptures_DoNotWaitOnEventOwnerIndex(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await PrepareNeighborAsync(host, cancellationToken);
        await host.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO `Link` (`Inventory`, `Source`, `Target`)
            VALUES ('other','A','X'),('other','Z','Y')
            """,
            cancellationToken);

        // Act
        var observed = await InsertAcrossBoundaryAsync(database, host, cancellationToken, enrolled: true);

        // Assert
        AssertCompleted(observed);
        Assert.Null(observed.Wait);
    }

    private static async Task PrepareNeighborAsync(
        NativeContext host,
        CancellationToken cancellationToken
    )
    {
        await InstallAsync(host, cancellationToken);

        // WHY: Closing B -> A reaches sink F past the last source D. The current read for
        // outgoing edges of F probes the boundary without relying on purging deleted rows.
        await host.Database.ExecuteSqlRawAsync(
            "INSERT INTO `Link` (`Inventory`, `Source`, `Target`) VALUES ('graph','B','F')",
            cancellationToken);

        await host.Database.ExecuteSqlRawAsync("INSERT INTO `Inventory` (`Id`) VALUES ('other')", cancellationToken);
        await host.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO `Member` (`Inventory`, `Id`)
            VALUES ('other','A'),('other','X'),('other','Y'),('other','Z')
            """,
            cancellationToken);
    }

    /// <summary>Observes the competing write while the first Host transaction still owns its locks.</summary>
    private static async Task<NeighborObservation> InsertAcrossBoundaryAsync(
        NativeDatabase database,
        NativeContext host,
        CancellationToken cancellationToken,
        bool enrolled = false
    )
    {
        await using var writer = database.CreateContext();
        await using var observer = GraphPairGuardConcurrencyTests.Observer(database);
        await WriterReadBasisFixture.OpenOwnedSessionAsync(observer, WriterSnapshotProfile.Default, cancellationToken);
        await using var holding = await host.Database.BeginTransactionAsync(cancellationToken);
        await using var writing = await writer.Database.BeginTransactionAsync(cancellationToken);
        var holder = ((MySqlConnection)host.Database.GetDbConnection()).ServerThread;
        var waiter = ((MySqlConnection)writer.Database.GetDbConnection()).ServerThread;
        var result = new Result();
        long captures = 0;
        WriterLockWaitObservation? blocked = null;
        Task<int>? pending = null;
        Exception? failure = null;

        try
        {
            host.Add(
                new Link
                {
                    Source = "B",
                    Target = "A",
                });

            await Capture(host)
                .ExecuteAsync(
                    async (_, writeCancellationToken) =>
                    {
                        captures = await CapturesAsync(host, writeCancellationToken);
                        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, writeCancellationToken);
                    },
                    result.ReadAsync,
                    cancellationToken);

            pending = enrolled
                ? InsertEnrolledAsync(writer, cancellationToken)
                : writer.Database.ExecuteSqlRawAsync(
                    "INSERT INTO `Link` (`Inventory`, `Source`, `Target`) VALUES ('other','X','Y')",
                    cancellationToken);

            // WHY: Observe an actual wait or a completed write. Elapsed time cannot prove either outcome.
            while (!pending.IsCompleted
                && blocked is null)
            {
                blocked = await WriterReadBasisFixture.ReadLockWaitAsync(observer, waiter, holder, cancellationToken);
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        GraphReadCleanup.Throw(
            await GraphPairGuardConcurrencyTests.FinishWaitAsync(holding, writing, pending, failure));

        var affected = pending is null
            ? 0
            : await pending;

        return new NeighborObservation(captures, result, affected, blocked);
    }

    private static async Task<int> InsertEnrolledAsync(
        NativeContext writer,
        CancellationToken cancellationToken
    )
    {
        if (writer.Database.IsMariaDb())
        {
            writer.EnableGraphJournal(s_definition);
        }

        var mutations = writer
            .Graph<Membership>()
            .InGraph("other")
            .Structural()
            .Mutations();

        var request = mutations
            .ReachabilityDelta()
            .Structural()
            .IncludingCyclicSelfPairs();

        var capture = mutations
            .WithReachabilityDelta(request)
            .WithDirectChanges();

        var result = new Result();
        long registrations = 0;
        writer.Add(
            new Link
            {
                Inventory = "other",
                Source = "X",
                Target = "Y",
            });

        await capture.ExecuteAsync(
            async (_, writeCancellationToken) =>
            {
                registrations = await CapturesAsync(writer, writeCancellationToken);
                await writer.SaveGraphHostChangesAsync(writer.SaveChangesAsync, writeCancellationToken);
            },
            result.ReadAsync,
            cancellationToken);

        Assert.Equal(1, registrations);
        Assert.Equal([("A", "Y"), ("X", "Y")], result.Added);
        Assert.Empty(result.Removed);

        return result.Direct;
    }

    private static void AssertCompleted(
        NeighborObservation observed
    )
    {
        Assert.Equal(1, observed.Captures);
        Assert.Equal([("A", "A"), ("B", "A"), ("B", "B")], observed.Delta.Added);
        Assert.Equal(1, observed.Affected);
    }

    private sealed record NeighborObservation(
        long Captures,
        Result Delta,
        int Affected,
        WriterLockWaitObservation? Wait
    );
}
