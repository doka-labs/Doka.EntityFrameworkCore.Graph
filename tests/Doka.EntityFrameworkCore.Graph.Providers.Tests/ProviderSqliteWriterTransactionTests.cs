namespace Doka.Graph.Providers.Tests;

/// <summary>Admits SQLite graph writes only inside an active writable serializable Host transaction.</summary>
public sealed class ProviderSqliteWriterTransactionTests
{
    private readonly ProviderDatabaseFixture _fixture;

    public ProviderSqliteWriterTransactionTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>SQLite forms of the provider targets.</summary>
    public static TheoryData<string> SqliteTargets => ["sqlite", "sqlite-memory"];

    /// <summary>Each SQLite form with each disqualifying view pragma.</summary>
    public static TheoryData<string, string> PragmaCases => new()
    {
        { "sqlite", "PRAGMA read_uncommitted = 1" },
        { "sqlite", "PRAGMA query_only = 1" },
        { "sqlite-memory", "PRAGMA read_uncommitted = 1" },
        { "sqlite-memory", "PRAGMA query_only = 1" },
    };

    /// <summary>A serializable Host transaction without dirty reads or query-only mode admits the write.</summary>
    [Theory]
    [MemberData(nameof(SqliteTargets))]
    public async Task ClearEdgesAsync_SerializableWritableTransaction_IsAdmitted(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(host, cancellationToken, ProviderSeed.Edge(11, 1, 2));
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        // Act
        var cleared = await ProviderSeed
            .Writer(host)
            .Instance
            .ClearEdgesAsync(cancellationToken);

        // Assert
        Assert.Equal(new GraphRemoveBatchReceipt(1), cleared);
    }

    /// <summary>A shared-cache dirty-read Host transaction is not a serializable graph write view.</summary>
    [Fact]
    public async Task ClearEdgesAsync_SharedCacheReadUncommittedTransaction_IsRejected()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync("sqlite-memory", cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(host, cancellationToken, ProviderSeed.Edge(11, 1, 2));
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.ReadUncommitted,
            cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => ProviderSeed
            .Writer(host)
            .Instance
            .ClearEdgesAsync(cancellationToken));

        // Assert
        Assert.Equal(
            IsolationLevel.ReadUncommitted,
            transaction.GetDbTransaction()
                .IsolationLevel);

        Assert.Equal(
            GraphQueryFailureReason.IncompatibleReadView,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);
    }

    /// <summary>
    /// Without a shared cache, SQLite runs a requested dirty-read transaction as serializable, which admits the write.
    /// </summary>
    [Fact]
    public async Task ClearEdgesAsync_PrivateCacheReadUncommittedRequest_RunsAsSerializable()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync("sqlite", cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(host, cancellationToken, ProviderSeed.Edge(11, 1, 2));
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.ReadUncommitted,
            cancellationToken);

        // Act
        var cleared = await ProviderSeed
            .Writer(host)
            .Instance
            .ClearEdgesAsync(cancellationToken);

        // Assert
        Assert.Equal(
            IsolationLevel.Serializable,
            transaction.GetDbTransaction()
                .IsolationLevel);

        Assert.Equal(new GraphRemoveBatchReceipt(1), cleared);
    }

    /// <summary>A pragma enabled inside a serializable transaction still disqualifies the native view.</summary>
    [Theory]
    [MemberData(nameof(PragmaCases))]
    public async Task ClearEdgesAsync_EnabledViewPragma_IsRejected(
        string target,
        string pragma
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(host, cancellationToken, ProviderSeed.Edge(11, 1, 2));
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        await host.Database.ExecuteSqlRawAsync(pragma, cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => ProviderSeed
            .Writer(host)
            .Instance
            .ClearEdgesAsync(cancellationToken));

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.IncompatibleReadView,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);
    }

    /// <summary>A Host transaction committed natively behind its open wrapper rejects reads and writes.</summary>
    [Theory]
    [MemberData(nameof(SqliteTargets))]
    public async Task ShortestAndClearEdgesAsync_HostTransactionCommittedNatively_AreRejected(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(host, cancellationToken, ProviderSeed.Edge(11, 1, 4));
        var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        await host.Database.ExecuteSqlRawAsync("COMMIT", cancellationToken);

        // Act
        var read = await Record.ExceptionAsync(() => ProviderSeed
            .Scope(host)
            .PathsBetween(1, 4)
            .ShortestAsync(cancellationToken));

        var write = await Record.ExceptionAsync(() => ProviderSeed
            .Writer(host)
            .Instance
            .ClearEdgesAsync(cancellationToken));

        // WHY: The Host wrapper's own rollback finds no native transaction; that failure belongs to the Host.
        var disposal = await Record.ExceptionAsync(async () => await transaction.DisposeAsync());

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.IncompatibleReadView,
            Assert.IsType<GraphQueryException>(read)
                .Reason);

        Assert.Equal(
            GraphQueryFailureReason.IncompatibleReadView,
            Assert.IsType<GraphQueryException>(write)
                .Reason);

        Assert.IsType<SqliteException>(disposal);
    }
}
