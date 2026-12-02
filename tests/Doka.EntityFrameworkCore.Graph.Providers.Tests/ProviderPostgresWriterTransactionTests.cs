namespace Doka.Graph.Providers.Tests;

/// <summary>Admits PostgreSQL graph writes only inside an actually serializable Host transaction.</summary>
public sealed class ProviderPostgresWriterTransactionTests
{
    private readonly ProviderDatabaseFixture _fixture;

    public ProviderPostgresWriterTransactionTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Selects only actual PostgreSQL profiles.</summary>
    public static TheoryData<string> PostgresTargets
    {
        get
        {
            var targets = new TheoryData<string>();
            var selected = ProviderTarget.Selected();

            // WHY: Scan the indexed target selection in order when choosing the available PostgreSQL cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < selected.Count; index++)
            {
                if (selected[index].IsPostgres)
                {
                    targets.Add(selected[index].Alias);
                }
            }

            return targets;
        }
    }

    /// <summary>A serializable Host transaction admits the write.</summary>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(PostgresTargets))]
    public async Task ClearEdgesAsync_SerializableTransaction_IsAdmitted(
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

    /// <summary>A repeatable-read Host transaction lacks native phantom protection for graph writes.</summary>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(PostgresTargets))]
    public async Task ClearEdgesAsync_RepeatableReadTransaction_IsRejected(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(host, cancellationToken, ProviderSeed.Edge(11, 1, 2));
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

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

    /// <summary>
    /// A serializable request whose native transaction was lowered before its first query is rejected.
    /// </summary>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(PostgresTargets))]
    public async Task ClearEdgesAsync_NativelyLoweredSerializableRequest_IsRejected(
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

        // WHY: PostgreSQL accepts SET TRANSACTION before the transaction's first query, so the client-side
        // isolation level still reads serializable while the server runs repeatable read.
        await host.Database.ExecuteSqlRawAsync("SET TRANSACTION ISOLATION LEVEL REPEATABLE READ", cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => ProviderSeed
            .Writer(host)
            .Instance
            .ClearEdgesAsync(cancellationToken));

        // Assert
        Assert.Equal(
            IsolationLevel.Serializable,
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
    public async Task ClearEdgesAsync_HostTransactionCommittedNatively_IsASessionChange(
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

        await host.Database.ExecuteSqlRawAsync("COMMIT", cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => ProviderSeed
            .Writer(host)
            .Instance
            .ClearEdgesAsync(cancellationToken));

        // Assert
        var rejection = Assert.IsType<GraphQueryException>(failure);
        Assert.Equal(GraphQueryFailureReason.SessionChanged, rejection.Reason);
        Assert.IsType<InvalidOperationException>(rejection.InnerException);
    }
}
