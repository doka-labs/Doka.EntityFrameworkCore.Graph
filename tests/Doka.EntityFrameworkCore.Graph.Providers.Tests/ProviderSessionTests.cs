namespace Doka.Graph.Providers.Tests;

/// <summary>Tests native read-view and session ownership boundaries through public operations.</summary>
public sealed class ProviderSessionTests
{
    private readonly ProviderDatabaseFixture _fixture;

    public ProviderSessionTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>A multi-statement traversal requires a suitable actual Host view instead of assuming one.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ShortestAsync_MissingHostReadView_IsRejectedBeforeTraversal(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(database, host, cancellationToken, ProviderSeed.Edge(11, 1, 4));
        var graph = ProviderSeed.Scope(host);

        // Act
        var failure = await Record.ExceptionAsync(() => graph
            .PathsBetween(1, 4)
            .ShortestAsync(cancellationToken));

        var state = host.Database.GetDbConnection()
            .State;

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.IncompatibleReadView,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.Equal(ConnectionState.Closed, state);
        Assert.Null(host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    /// <summary>Rejects the real incompatible level or SQLite's enabled dirty-read pragma.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ShortestAsync_IncompatibleNativeReadView_IsNotQualifiedFromAProviderDefault(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(database, host, cancellationToken, ProviderSeed.Edge(11, 1, 4));
        var isolation = database.Target.IsSqlite
            ? IsolationLevel.Serializable
            : IsolationLevel.ReadCommitted;

        await using var transaction = await host.Database.BeginTransactionAsync(isolation, cancellationToken);

        if (database.Target.IsSqlite)
        {
            await host.Database.ExecuteSqlRawAsync("PRAGMA read_uncommitted = 1", cancellationToken);
        }

        // Act
        var failure = await Record.ExceptionAsync(() => ProviderSeed
            .Scope(host)
            .PathsBetween(1, 4)
            .ShortestAsync(cancellationToken));

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.IncompatibleReadView,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    /// <summary>
    /// The physical connection gate also protects two independent contexts borrowing the same connection.
    /// </summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task LongCountAsync_HeldIterator_RejectsASecondContextOperationOnTheSameNativeConnection(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(database, host, cancellationToken, ProviderSeed.Edge(11, 1, 4));
        await using var transaction =
            await host.Database.BeginTransactionAsync(database.Target.ReadIsolation, cancellationToken);

        await using var borrowed = database.CreateContext(sharedConnection: host.Database.GetDbConnection());
        await borrowed.Database.UseTransactionAsync(transaction.GetDbTransaction(), cancellationToken);
        await using var iterator = ProviderSeed
            .Scope(host)
            .Nodes
            .AsAsyncEnumerable(cancellationToken)
            .GetAsyncEnumerator(cancellationToken);

        var firstMoved = await iterator.MoveNextAsync();

        // Act
        var failure = await Record.ExceptionAsync(() => ProviderSeed
            .Scope(borrowed)
            .Nodes
            .LongCountAsync(cancellationToken));

        // WHY: Release the active iterator before proving the same Host context can execute another node query.
        // ReSharper disable once DisposeOnUsingVariable
        await iterator.DisposeAsync();
        var recovered = await ProviderSeed
            .Scope(host)
            .Nodes
            .LongCountAsync(cancellationToken);

        // Assert
        Assert.True(firstMoved);
        Assert.Equal(
            GraphQueryFailureReason.OverlappingOperation,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.Equal(6L, recovered);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Empty(borrowed.ChangeTracker.Entries());
    }

    /// <summary>Rejects close/reopen even if the underlying pool or SQLite address returns the same store.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task CloseAsync_Connection_CloseAndReopenInvalidatesAHeldLogicalOperation(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(database, host, cancellationToken, ProviderSeed.Edge(11, 1, 4));
        await using var transaction =
            await host.Database.BeginTransactionAsync(database.Target.ReadIsolation, cancellationToken);

        var iterator = ProviderSeed
            .Scope(host)
            .Nodes
            .AsAsyncEnumerable(cancellationToken)
            .GetAsyncEnumerator(cancellationToken);

        var firstMoved = await iterator.MoveNextAsync();

        // Act
        await host
            .Database
            .GetDbConnection()
            .CloseAsync();

        await host
            .Database
            .GetDbConnection()
            .OpenAsync(cancellationToken);

        var failure = await Record.ExceptionAsync(async () => _ = await iterator.MoveNextAsync());
        var cleanup = await Record.ExceptionAsync(async () => await iterator.DisposeAsync());

        // Assert
        Assert.True(firstMoved);
        IReadOnlyList<Exception> failures = failure is AggregateException aggregate
            ? aggregate.Flatten()
                .InnerExceptions
            : new List<Exception> { Assert.IsType<Exception>(failure, exactMatch: false) };

        Assert.NotEmpty(failures);
        Assert.All(
            failures,
            error => Assert.Equal(
                GraphQueryFailureReason.SessionChanged,
                Assert.IsType<GraphQueryException>(error)
                    .Reason));

        Assert.Null(cleanup);
        Assert.Empty(host.ChangeTracker.Entries());
    }
}
