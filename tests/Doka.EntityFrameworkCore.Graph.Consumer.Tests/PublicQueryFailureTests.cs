namespace Doka.Graph.Consumer.Tests;

/// <summary>Checks public query failures, exploration and resource lifetimes from an external consumer.</summary>
public sealed class PublicQueryFailureTests
{
    private readonly ConsumerDatabaseFixture _fixture;

    public PublicQueryFailureTests(
        ConsumerDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Exact traversal fails on exhaustion while exploration reports an unproved stopped set.</summary>
    [Theory]
    [MemberData(nameof(ScimMembershipConsumerTests.Targets), MemberType = typeof(ScimMembershipConsumerTests))]
    public async Task ToListAsync_ZeroTransitionBudget_DistinguishesExactFailureFromExploratoryStop(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await ScimMembershipConsumerTests.SeedAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var query = context
            .Graph<ScimMembershipGraph>()
            .InGraph(ScimMembershipConsumerTests.DirectoryId)
            .Structural()
            .WithQueryOptions(new GraphQueryOptions { MaxExaminedTransitions = 0 })
            .ReachableFrom(ScimMembershipConsumerTests.UserKey);

        // Act
        var failure = await Record.ExceptionAsync(() => query.ToListAsync(cancellationToken));
        var exploration = await query.ExploreAsync(cancellationToken);
        var reusable = await context
            .Graph<ScimMembershipGraph>()
            .InGraph(ScimMembershipConsumerTests.DirectoryId)
            .Structural()
            .Nodes
            .LongCountAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphBudgetKind.ExaminedTransitions,
            Assert.IsType<GraphBudgetExceededException>(failure)
                .Budget);

        Assert.False(exploration.IsComplete);
        Assert.Equal(GraphStopReason.TransitionLimit, exploration.StopReason);
        Assert.Empty(exploration);
        Assert.Equal(7L, reusable);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    /// <summary>A stopped page keeps page completeness separate from an independently proved total.</summary>
    [Theory]
    [MemberData(nameof(ScimMembershipConsumerTests.Targets), MemberType = typeof(ScimMembershipConsumerTests))]
    public async Task ToPageAsync_ZeroRetainedBudget_NeverAdvertisesAnUnprovedCompletePage(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await ScimMembershipConsumerTests.SeedAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var query = context
            .Graph<ScimMembershipGraph>()
            .InGraph(ScimMembershipConsumerTests.DirectoryId)
            .Structural()
            .WithQueryOptions(new GraphQueryOptions { MaxRetainedSearchStates = 0 })
            .Nodes
            .OrderBy(node => node.Key.Id);

        var request = new GraphPageRequest.Offset(0, 2, true);

        // Act
        var failure = await Record.ExceptionAsync(() => query.ToPageAsync(request, cancellationToken));
        var exploration = await query.ExplorePageAsync(request, cancellationToken);

        // Assert
        Assert.Equal(
            GraphBudgetKind.RetainedSearchStates,
            Assert.IsType<GraphBudgetExceededException>(failure)
                .Budget);

        Assert.Equal(GraphStopReason.RetainedStateLimit, exploration.StopReason);
        Assert.False(exploration.IsComplete);
        Assert.True(exploration.TotalCountRequested);
        Assert.Null(exploration.ProvenPage);
        Assert.True(exploration.ProvenTotalCount is null or 7L);
        Assert.Empty(exploration.Candidates);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    /// <summary>Pre-canceled exact and exploratory terminals preserve cancellation before graph IO.</summary>
    [Theory]
    [MemberData(nameof(ScimMembershipConsumerTests.Targets), MemberType = typeof(ScimMembershipConsumerTests))]
    public async Task ToListAsync_CanceledTerminals_NeverConvertCancellationToAnExplorationStop(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        var query = context
            .Graph<ScimMembershipGraph>()
            .InGraph(ScimMembershipConsumerTests.DirectoryId)
            .Structural()
            .Nodes;

        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        await canceled.CancelAsync();

        // Act
        var exact = await Record.ExceptionAsync(() => query.ToListAsync(canceled.Token));
        var exploratory = await Record.ExceptionAsync(() => query.ExploreAsync(canceled.Token));
        var page = await Record.ExceptionAsync(() => query.ExplorePageAsync(
            new GraphPageRequest.Offset(0, 0, true),
            canceled.Token));

        // Assert
        Assert.Equal(
            canceled.Token,
            Assert.IsType<OperationCanceledException>(exact, exactMatch: false)
                .CancellationToken);

        Assert.Equal(
            canceled.Token,
            Assert.IsType<OperationCanceledException>(exploratory, exactMatch: false)
                .CancellationToken);

        Assert.Equal(
            canceled.Token,
            Assert.IsType<OperationCanceledException>(page, exactMatch: false)
                .CancellationToken);

        Assert.Equal(
            ConnectionState.Closed,
            context.Database.GetDbConnection()
                .State);

        Assert.Empty(context.ChangeTracker.Entries());
    }

    /// <summary>Foreign-context Host composition is rejected while both borrowed connections remain closed.</summary>
    [Theory]
    [MemberData(nameof(ScimMembershipConsumerTests.Targets), MemberType = typeof(ScimMembershipConsumerTests))]
    public async Task WhereExists_ForeignContextHostQuery_IsRejectedDuringDescription(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var foreign = database.CreateContext();
        var nodes = context
            .Graph<ScimMembershipGraph>()
            .InGraph(ScimMembershipConsumerTests.DirectoryId)
            .Structural()
            .Nodes;

        // Act
        var failure = Record.Exception(() => nodes.WhereExists(

            // WHY: Record.Exception invokes this query construction before the foreign context is disposed.
            // ReSharper disable once AccessToDisposedClosure
            foreign.Resources,
            (node, resource) => node.Key.Kind == resource.Kind && node.Key.Id == resource.Id));

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.InvalidRequest,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.Equal(
            ConnectionState.Closed,
            context.Database.GetDbConnection()
                .State);

        Assert.Equal(
            ConnectionState.Closed,
            foreign.Database.GetDbConnection()
                .State);

        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Empty(foreign.ChangeTracker.Entries());
    }

    /// <summary>Empty result requests still validate explicit required anchors before returning a page.</summary>
    [Theory]
    [MemberData(nameof(ScimMembershipConsumerTests.Targets), MemberType = typeof(ScimMembershipConsumerTests))]
    public async Task ToPageAsync_MissingRequiredAnchor_IsNotHiddenByZeroPageSizeOrFalseFilter(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await ScimMembershipConsumerTests.SeedAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var query = context
            .Graph<ScimMembershipGraph>()
            .InGraph(ScimMembershipConsumerTests.DirectoryId)
            .Structural()
            .ReachableFrom(new ScimResourceKey(ScimResourceKinds.User, "absent-consumer-anchor"))
            .Where(_ => false);

        // Act
        var failure = await Record.ExceptionAsync(() => query.ToPageAsync(
            new GraphPageRequest.Offset(0, 0),
            cancellationToken));

        var reusable = await context
            .Graph<ScimMembershipGraph>()
            .InGraph(ScimMembershipConsumerTests.DirectoryId)
            .Structural()
            .Nodes
            .AnyAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphReferenceRole.Node,
            Assert.IsType<GraphReferenceException>(failure)
                .Role);

        Assert.True(reusable);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    /// <summary>Early async disposal releases native ownership before another terminal reuses the context.</summary>
    [Theory]
    [MemberData(nameof(ScimMembershipConsumerTests.Targets), MemberType = typeof(ScimMembershipConsumerTests))]
    public async Task AsAsyncEnumerable_EarlyStreamDisposal_ReleasesReadersAndAllowsContextReuse(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await ScimMembershipConsumerTests.SeedAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var query = context
            .Graph<ScimMembershipGraph>()
            .InGraph(ScimMembershipConsumerTests.DirectoryId)
            .Structural()
            .Nodes;

        var returned = 0;

        // Act
        await foreach (var _ in query
            .AsAsyncEnumerable(cancellationToken)

            // WHY: AsAsyncEnumerable already receives the same token;
            // keep the enumeration cancellation contract explicit.
            // ReSharper disable once RedundantWithCancellation
            .WithCancellation(cancellationToken))
        {
            returned++;

            break;
        }

        var remaining = await query.LongCountAsync(cancellationToken);

        // Assert
        Assert.Equal(1, returned);
        Assert.Equal(7L, remaining);
        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Empty(context.ChangeTracker.Entries());
    }
}
