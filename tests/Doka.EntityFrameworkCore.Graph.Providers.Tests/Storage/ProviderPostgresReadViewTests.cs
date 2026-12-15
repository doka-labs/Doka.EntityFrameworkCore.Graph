namespace Doka.Graph.Providers.Tests;

/// <summary>Qualifies the actual PostgreSQL read view behind a Host transaction.</summary>
public sealed class ProviderPostgresReadViewTests
{
    private readonly ProviderDatabaseFixture _fixture;

    public ProviderPostgresReadViewTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Selects only actual PostgreSQL profiles.</summary>
    public static TheoryData<string> PostgresTargets => ProviderPostgresWriterTransactionTests.PostgresTargets;

    /// <summary>
    /// A repeatable-read request whose native transaction was lowered before its first query is rejected.
    /// </summary>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(PostgresTargets))]
    public async Task ShortestAsync_NativelyLoweredRepeatableReadRequest_IsRejected(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(host, cancellationToken, ProviderSeed.Edge(11, 1, 4));
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        // WHY: PostgreSQL accepts SET TRANSACTION before the transaction's first query, so the client-side
        // isolation level still reads repeatable read while the server runs read committed.
        await host.Database.ExecuteSqlRawAsync("SET TRANSACTION ISOLATION LEVEL READ COMMITTED", cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => ProviderSeed
            .Scope(host)
            .PathsBetween(1, 4)
            .ShortestAsync(cancellationToken));

        // Assert
        Assert.Equal(
            IsolationLevel.RepeatableRead,
            transaction.GetDbTransaction()
                .IsolationLevel);

        Assert.Equal(
            GraphQueryFailureReason.IncompatibleReadView,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);
    }

    /// <summary>A Host transaction completed on the wire behind its open wrapper is a changed session.</summary>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(PostgresTargets))]
    public async Task ShortestAsync_HostTransactionCommittedNatively_IsASessionChange(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(host, cancellationToken, ProviderSeed.Edge(11, 1, 4));
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        await host.Database.ExecuteSqlRawAsync("COMMIT", cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => ProviderSeed
            .Scope(host)
            .PathsBetween(1, 4)
            .ShortestAsync(cancellationToken));

        // Assert
        var rejection = Assert.IsType<GraphQueryException>(failure);
        Assert.Equal(GraphQueryFailureReason.SessionChanged, rejection.Reason);
        Assert.IsType<InvalidOperationException>(rejection.InnerException);
    }
}
