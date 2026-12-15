namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphNodeIndexAccessLifecycleTests
{
    private static readonly double[] s_rangeLower = [-1, -1];
    private static readonly double[] s_rangeUpper = [11, 11];

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>A native SQLite WAL reader retains its read view while another Host retires its rows.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MoveNextAsync_OtherHostRetirement_PreservesAnAlreadyRunningNativeRead(
        bool ordered
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = Path.Combine(Path.GetTempPath(), $"graph-index-reader-{Guid.NewGuid():N}.db");
        var connectionString = WalConnectionString(path);

        try
        {
            await using var firstConnection = new SqliteConnection(connectionString);
            await firstConnection.OpenAsync(cancellationToken);
            await using var firstContext = new DatabaseFixedContext(SqliteGraphOptions(firstConnection));

            await firstContext.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL", cancellationToken);
            await firstContext.Database.EnsureCreatedAsync(cancellationToken);
            await using var setupTransaction = await firstContext.Database.BeginTransactionAsync(cancellationToken);
            StageRetentionRows(firstContext);
            await firstContext.SaveChangesAsync(cancellationToken);
            var graph = firstContext
                .Graph<AccessGraph>()
                .InGraph(1);

            using var oldKd = await graph
                .KdIndex("spatial")
                .RefreshAsync(cancellationToken);

            using var oldOrdered = await graph
                .OrderedIndex<long>("ordered")
                .RefreshAsync(cancellationToken);

            using var currentKd = await graph
                .KdIndex("spatial")
                .RefreshAsync(cancellationToken);

            using var currentOrdered = await graph
                .OrderedIndex<long>("ordered")
                .RefreshAsync(cancellationToken);

            await setupTransaction.CommitAsync(cancellationToken);

            // WHY: Finish the setup transaction before opening the deferred WAL reader needed for a concurrent
            // writer.
            // ReSharper disable once DisposeOnUsingVariable
            await setupTransaction.DisposeAsync();

            // WHY: A deferred WAL read transaction admits the other connection's writer without upgrading this reader.
            await using var nativeRead = firstConnection.BeginTransaction(IsolationLevel.Serializable, deferred: true);
            await using var readTransaction = await firstContext.Database.UseTransactionAsync(
                nativeRead,
                cancellationToken);

            var source = ordered
                ? OrderedRows(oldOrdered, cancellationToken)
                : SpatialRows(oldKd, cancellationToken);

            await using var cursor = source.GetAsyncEnumerator(cancellationToken);
            await using var secondConnection = new SqliteConnection(connectionString);
            await secondConnection.OpenAsync(cancellationToken);
            await using var secondContext = new DatabaseFixedContext(SqliteGraphOptions(secondConnection));

            List<long> keys = [];

            // Act
            var first = await cursor.MoveNextAsync();

            if (first)
            {
                keys.Add(cursor.Current);
            }

            await using (var writeTransaction = await secondContext.Database.BeginTransactionAsync(cancellationToken))
            {
                var otherGraph = secondContext
                    .Graph<AccessGraph>()
                    .InGraph(1);

                if (ordered)
                {
                    await otherGraph
                        .OrderedIndex<long>("ordered")
                        .RetireAsync(oldOrdered.Generation, cancellationToken);
                }
                else
                {
                    await otherGraph
                        .KdIndex("spatial")
                        .RetireAsync(oldKd.Generation, cancellationToken);
                }

                await writeTransaction.CommitAsync(cancellationToken);
            }

            while (await cursor.MoveNextAsync())
            {
                keys.Add(cursor.Current);
            }

            // Assert
            Assert.True(first);
            Assert.Equal(
                ordered
                    ? s_initialOrdered
                    : s_initialKd,
                keys);
        }
        finally
        {
            // WHY: Both independent connections are closed before their uniquely owned WAL database files are removed.
            File.Delete(path);
            File.Delete(path + "-wal");
            File.Delete(path + "-shm");
        }
    }

    private static string WalConnectionString(
        string path
    ) => new SqliteConnectionStringBuilder
    {
        DataSource = path,
        ForeignKeys = true,
        Pooling = false,
        DefaultTimeout = 0,
    }.ToString();

    private static DbContextOptions SqliteGraphOptions(
        SqliteConnection connection
    ) => new DbContextOptionsBuilder().UseSqlite(
            connection,
            provider => provider
                .CommandTimeout(0)
                .UseGraphs())
        .Options;

    private static void StageRetentionRows(
        DbContext context
    )
    {
        context.Add(new Instance { Id = 1 });
        context.AddRange(
            new Node
            {
                GraphId = 1,
                Id = 1,
                X = 0,
                Y = 0,
                Rank = 20,
                Active = true,
            },
            new Node
            {
                GraphId = 1,
                Id = 2,
                X = 10,
                Y = 10,
                Rank = 10,
                Active = true,
            });
    }

    private static async IAsyncEnumerable<long> SpatialRows(
        GraphKdIndexSnapshot<int, long> snapshot,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        await foreach (var match in snapshot
            .WithinRange(s_rangeLower, s_rangeUpper)
            .ReadAsync(cancellationToken)

            // WHY: The public iterator shares the required factory/demand token without a linked token allocation.
            // ReSharper disable once RedundantWithCancellation
            .WithCancellation(cancellationToken)
            .ConfigureAwait(false))
        {
            yield return match.Node.Key;
        }
    }

    private static async IAsyncEnumerable<long> OrderedRows(
        GraphOrderedIndexSnapshot<int, long, long> snapshot,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        await foreach (var entry in snapshot
            .Enumerate(false)
            .ReadAsync(cancellationToken)

            // WHY: The public iterator shares the required factory/demand token without a linked token allocation.
            // ReSharper disable once RedundantWithCancellation
            .WithCancellation(cancellationToken)
            .ConfigureAwait(false))
        {
            yield return entry.Reference.Key;
        }
    }

    /// <summary>Retains a retired spatial generation until every alias in the actual Host rental is disposed.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RetireAsync_RetainedSpatialAliases_ProtectReadsPagesAndRetirement(
        bool synchronous
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(true, synchronous, cancellationToken);
        using var first = await fixture.Kd.RefreshAsync(cancellationToken);
        using var alias = await fixture.Kd.OpenAsync(cancellationToken);
        using var current = await fixture.Kd.RefreshAsync(cancellationToken);
        var generation = first.Generation;

        // Act
        var heldFailure = await Record.ExceptionAsync(() => fixture.Kd.RetireAsync(generation, cancellationToken));
        var dropFailure = await Record.ExceptionAsync(() => fixture.Kd.DropAsync(cancellationToken));
        var keys = await KdKeysAsync(first, cancellationToken);
        var page = await first
            .Nearest(s_origin, 10)
            .ToPageAsync(new GraphPageRequest.Offset(0, 1, true), cancellationToken);

        // WHY: Release only one reader alias before proving another alias still pins and can read the same
        // generation.
        // ReSharper disable once DisposeOnUsingVariable
        first.Dispose();
        var aliasFailure = await Record.ExceptionAsync(() => fixture.Kd.RetireAsync(generation, cancellationToken));
        var aliasKeys = await KdKeysAsync(alias, cancellationToken);

        // WHY: Release the last historical reader alias before proving explicit retirement can remove its generation.
        // ReSharper disable once DisposeOnUsingVariable
        alias.Dispose();
        await fixture.Kd.RetireAsync(generation, cancellationToken);

        // WHY: Release the current reader pin before dropping the publication and checking physical cleanup.
        // ReSharper disable once DisposeOnUsingVariable
        current.Dispose();
        await fixture.Kd.DropAsync(cancellationToken);
        var inactive = await Record.ExceptionAsync(() => fixture.Kd.OpenAsync(cancellationToken));
        var rows = await fixture
            .Context
            .Set<Node>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.IsType<GraphQueryException>(heldFailure);
        Assert.IsType<GraphQueryException>(dropFailure);
        Assert.IsType<GraphQueryException>(aliasFailure);
        Assert.IsType<GraphQueryException>(inactive);
        Assert.Equal(s_initialKd, keys);
        Assert.Equal(s_initialKd, aliasKeys);
        Assert.Equal(
            1,
            Assert.Single(page.Items)
                .Node.Key);

        Assert.Equal(2, page.TotalCount);
        Assert.Equal(3, rows);
    }

    /// <summary>Retains an ordered generation and its pages until its final same-rental alias is disposed.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RetireAsync_RetainedOrderedAliases_ProtectReadsPagesAndRetirement(
        bool synchronous
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(true, synchronous, cancellationToken);
        using var first = await fixture.Ordered.RefreshAsync(cancellationToken);
        using var alias = await fixture.Ordered.OpenAsync(cancellationToken);
        using var current = await fixture.Ordered.RefreshAsync(cancellationToken);
        var generation = first.Generation;

        // Act
        var heldFailure = await Record.ExceptionAsync(() => fixture.Ordered.RetireAsync(generation, cancellationToken));
        var dropFailure = await Record.ExceptionAsync(() => fixture.Ordered.DropAsync(cancellationToken));
        var keys = await OrderedKeysAsync(first, cancellationToken);
        var page = await first
            .Enumerate(false)
            .ToPageAsync(new GraphPageRequest.Offset(0, 1, true), cancellationToken);

        // WHY: Release only one reader alias before proving another alias still pins and can read the same
        // generation.
        // ReSharper disable once DisposeOnUsingVariable
        first.Dispose();
        var aliasFailure = await Record.ExceptionAsync(() => fixture.Ordered.RetireAsync(
            generation,
            cancellationToken));

        var aliasKeys = await OrderedKeysAsync(alias, cancellationToken);

        // WHY: Release the last historical reader alias before proving explicit retirement can remove its generation.
        // ReSharper disable once DisposeOnUsingVariable
        alias.Dispose();
        await fixture.Ordered.RetireAsync(generation, cancellationToken);

        // WHY: Release the current reader pin before dropping the publication and checking physical cleanup.
        // ReSharper disable once DisposeOnUsingVariable
        current.Dispose();
        await fixture.Ordered.DropAsync(cancellationToken);
        var inactive = await Record.ExceptionAsync(() => fixture.Ordered.OpenAsync(cancellationToken));
        var rows = await fixture
            .Context
            .Set<Node>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.IsType<GraphQueryException>(heldFailure);
        Assert.IsType<GraphQueryException>(dropFailure);
        Assert.IsType<GraphQueryException>(aliasFailure);
        Assert.IsType<GraphQueryException>(inactive);
        Assert.Equal(s_initialOrdered, keys);
        Assert.Equal(s_initialOrdered, aliasKeys);
        Assert.Equal(
            2,
            Assert.Single(page.Items)
                .Reference.Key);

        Assert.Equal(2, page.TotalCount);
        Assert.Equal(3, rows);
    }

    /// <summary>Disposing a process view cannot dispose the private owner template or another view.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Dispose_DisposedProcessViews_LeaveCurrentPublicationReadable(
        bool synchronous
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(false, synchronous, cancellationToken);
        using var kd = await fixture.Kd.RefreshAsync(cancellationToken);
        using var ordered = await fixture.Ordered.RefreshAsync(cancellationToken);
        using var kdAlias = await fixture.Kd.OpenAsync(cancellationToken);
        using var orderedAlias = await fixture.Ordered.OpenAsync(cancellationToken);

        // Act
        // WHY: Release these reader owners while retaining independent aliases to prove the aliases still pin
        // readable generations.
        // ReSharper disable once DisposeOnUsingVariable
        kd.Dispose();

        // WHY: The ordered reader is released while an independent alias proves the generation stays pinned.
        // ReSharper disable once DisposeOnUsingVariable
        ordered.Dispose();
        using var openedKd = await fixture.Kd.OpenAsync(cancellationToken);
        using var openedOrdered = await fixture.Ordered.OpenAsync(cancellationToken);
        var kdKeys = await KdKeysAsync(openedKd, cancellationToken);
        var orderedKeys = await OrderedKeysAsync(openedOrdered, cancellationToken);
        var kdAliasKeys = await KdKeysAsync(kdAlias, cancellationToken);
        var orderedAliasKeys = await OrderedKeysAsync(orderedAlias, cancellationToken);

        // WHY: Invoke synchronously on the deliberately disposed reader to verify its rejection contract.
        // ReSharper disable once AccessToDisposedClosure
        var kdFailure = Record.Exception(() => kd.Nearest(s_origin, 1));

        // WHY: Invoke synchronously on the deliberately disposed reader to verify its rejection contract.
        // ReSharper disable once AccessToDisposedClosure
        var orderedFailure = Record.Exception(() => ordered.Enumerate(false));

        // Assert
        Assert.Equal(s_initialKd, kdKeys);
        Assert.Equal(s_initialOrdered, orderedKeys);
        Assert.Equal(s_initialKd, kdAliasKeys);
        Assert.Equal(s_initialOrdered, orderedAliasKeys);
        Assert.IsType<ObjectDisposedException>(kdFailure);
        Assert.IsType<ObjectDisposedException>(orderedFailure);
    }
}
