namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Qualifies telemetry on actual public graph terminals and native SQLite operations.</summary>
[Collection(GraphTelemetryIsolation.Name)]
public sealed class GraphTelemetryPublicTests
{
    /// <summary>Attaching a listener changes no commands and never exports mapping or Host payloads.</summary>
    [Fact]
    public async Task ContainsNodeAsync_Listener_DoesNotChangePublicMembershipSqlOrDiscloseGraphValues()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await GraphTelemetryDatabase.CreateAsync(cancellationToken);
        await using var transaction = await database.Context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        // Act
        var unobserved = await database.Scope.ContainsNodeAsync(1, cancellationToken);
        var originalSql = database.Commands.Sql.ToArray();
        database.Commands.Sql.Clear();
        using var listener = new GraphTelemetryProbe();
        var observed = await database.Scope.ContainsNodeAsync(1, cancellationToken);

        // Assert
        Assert.True(unobserved);
        Assert.True(observed);
        Assert.NotEmpty(originalSql);
        Assert.Equal(originalSql, database.Commands.Sql);
        var activity = Assert.Single(listener.Activities);
        Assert.Equal("graph.query.contains_node", activity.OperationName);
        Assert.Equal("sqlite", activity.GetTagItem("graph.provider"));
        Assert.DoesNotContain("private-", string.Join(" ", activity.TagObjects.Select(pair => pair.Value)));
        Assert.Equal("completed", activity.GetTagItem("graph.outcome"));
    }

    /// <summary>Composed set and page/count execution emits one logical terminal, not subquery spans.</summary>
    [Theory]
    [InlineData("list", "graph.query.list")]
    [InlineData("any", "graph.query.any")]
    [InlineData("count", "graph.query.count")]
    [InlineData("page", "graph.query.page")]
    [InlineData("empty-page", "graph.query.page")]
    public async Task ToListAsync_PublicSetTerminals_HaveOneCompletedLogicalLifetime(
        string terminal,
        string expectedOperation
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await GraphTelemetryDatabase.CreateAsync(cancellationToken);
        await using var transaction = await database.Context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var query = database
            .Scope
            .ReachableFrom(1)
            .Where(node => node.Key > 0)
            .Select(node => node.Key);

        using var listener = new GraphTelemetryProbe();

        // Act
        object result = terminal switch
        {
            "list" => await query.ToListAsync(cancellationToken),
            "any" => await query.AnyAsync(cancellationToken),
            "count" => await query.LongCountAsync(cancellationToken),
            "page" => await query.ToPageAsync(new GraphPageRequest.Offset(0, 1, IncludeCount: true), cancellationToken),
            "empty-page" => await query.ToPageAsync(
                new GraphPageRequest.Offset(20, 1, IncludeCount: true),
                cancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(terminal)),
        };

        // Assert
        Assert.NotNull(result);
        var activity = Assert.Single(listener.Activities);
        Assert.Equal(expectedOperation, activity.OperationName);
        Assert.Equal("completed", activity.GetTagItem("graph.outcome"));
        Assert.Equal("sqlite", activity.GetTagItem("graph.provider"));
        Assert.Single(listener.Measurements, item => item.Name == GraphTelemetry.OperationsInstrumentName);
        Assert.Same(transaction, database.Context.Database.CurrentTransaction);
    }

    /// <summary>Stream telemetry starts at first demand and distinguishes early disposal from EOF.</summary>
    [Fact]
    public async Task MoveNextAsync_PublicStream_IsLazyAndEarlyDisposalFinishesItsOwnedLifetime()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await GraphTelemetryDatabase.CreateAsync(cancellationToken);
        await using var transaction = await database.Context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        using var consumer = new Activity("consumer").Start();
        using var listener = new GraphTelemetryProbe();
        database.Commands.ActivityNames.Clear();
        var sequence = database.Scope.Nodes.AsAsyncEnumerable(cancellationToken);
        var reader = sequence.GetAsyncEnumerator(cancellationToken);
        var beforeDemand = listener.Activities.Count;

        // Act
        var moved = await reader.MoveNextAsync();
        var duringPause = Activity.Current;
        var beforeDispose = listener.Activities.Count;
        await reader.DisposeAsync();

        // Assert
        Assert.Equal(0, beforeDemand);
        Assert.Equal(0, beforeDispose);
        Assert.True(moved);
        Assert.Same(consumer, duringPause);
        Assert.Same(consumer, Activity.Current);
        Assert.NotEmpty(database.Commands.ActivityNames);
        Assert.All(database.Commands.ActivityNames, name => Assert.Equal("graph.query.stream", name));
        var activity = Assert.Single(listener.Activities);
        Assert.Equal("graph.query.stream", activity.OperationName);
        Assert.Equal("disposed", activity.GetTagItem("graph.outcome"));
        Assert.Same(transaction, database.Context.Database.CurrentTransaction);
    }

    /// <summary>Natural stream exhaustion records a completed proof after reader cleanup.</summary>
    [Fact]
    public async Task AsAsyncEnumerable_PublicStreamEOF_FinishesOnceAfterConsumption()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await GraphTelemetryDatabase.CreateAsync(cancellationToken);
        await using var transaction = await database.Context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        using var listener = new GraphTelemetryProbe();
        var values = new List<long>();

        // Act
        await foreach (var node in database
            .Scope
            .Nodes
            .AsAsyncEnumerable(cancellationToken)

            // WHY: AsAsyncEnumerable already receives the same token;
            // keep the enumeration cancellation contract explicit.
            // ReSharper disable once RedundantWithCancellation
            .WithCancellation(cancellationToken))
        {
            values.Add(node.Key);
        }

        // Assert
        Assert.Equal([1L, 2L, 3L], values.Order());
        Assert.Equal(
            "completed",
            Assert
                .Single(listener.Activities)
                .GetTagItem("graph.outcome"));

        Assert.Single(listener.Measurements, item => item.Name == GraphTelemetry.OperationsInstrumentName);
    }

    /// <summary>Cancellation during a consumer pause is reported after the original reader is released.</summary>
    [Fact]
    public async Task MoveNextAsync_PublicStreamCancellation_RetainsItsTokenAndFailedLifetime()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await GraphTelemetryDatabase.CreateAsync(cancellationToken);
        await using var transaction = await database.Context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        using var listener = new GraphTelemetryProbe();
        await using var reader = database
            .Scope
            .Nodes
            .AsAsyncEnumerable(cancellation.Token)
            .GetAsyncEnumerator(cancellation.Token);

        // Act
        var first = await reader.MoveNextAsync();

        // WHY: Keep the controlled cancellation point synchronous before observing or releasing the paused read and
        // its ownership state.
        // ReSharper disable once MethodHasAsyncOverload
        cancellation.Cancel();
        var failure = await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await reader.MoveNextAsync());

        // Assert
        Assert.True(first);
        Assert.Equal(cancellation.Token, failure.CancellationToken);
        Assert.Equal(
            "cancelled",
            Assert
                .Single(listener.Activities)
                .GetTagItem("graph.outcome"));

        Assert.Same(transaction, database.Context.Database.CurrentTransaction);
    }

    /// <summary>Single and bulk additions have public native consumers under the same terminal contract.</summary>
    [Theory]
    [InlineData(false, "graph.mutation.edge_ensure")]
    [InlineData(true, "graph.mutation.bulk")]
    public async Task ExecuteAsync_PublicMutationRoutes_EmitOneLogicalCompletion(
        bool bulk,
        string expectedOperation
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await GraphTelemetryDatabase.CreateAsync(cancellationToken);
        await using var transaction = await database.Context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var writer = database.Scope.Mutations();
        using var listener = new GraphTelemetryProbe();

        // Act
        object receipt = bulk
            ? await writer
                .AddNamedEdges([new NamedEdgeInput<long, long>(12, new EdgeInput<long>(2, 3))])
                .ExecuteAsync(cancellationToken)
            : await writer.AddNamedEdgeAsync(12, new EdgeInput<long>(2, 3), cancellationToken);

        // Assert
        Assert.NotNull(receipt);
        var activity = Assert.Single(listener.Activities);
        Assert.Equal(expectedOperation, activity.OperationName);
        Assert.Equal("completed", activity.GetTagItem("graph.outcome"));
        Assert.Single(listener.Measurements, item => item.Name == GraphTelemetry.OperationsInstrumentName);
    }

    /// <summary>Real grouped mutations share one trace while preserving actual native graph effects.</summary>
    [Fact]
    public async Task ExecuteAsync_PublicAtomicGroup_SuppressesChildMutationSpans()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await GraphTelemetryDatabase.CreateAsync(cancellationToken);
        await using var transaction = await database.Context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var writer = database.Scope.Mutations();
        using var listener = new GraphTelemetryProbe();

        // Act
        var receipt = await writer.ExecuteAsync(
            async (group, innerCancellationToken) =>
            {
                await group.AddNamedEdgeAsync(12, new EdgeInput<long>(2, 3), innerCancellationToken);
                await group.AddNamedEdgeAsync(13, new EdgeInput<long>(1, 3), innerCancellationToken);
            },
            cancellationToken);

        // Assert
        Assert.Equal(2, receipt.CompletedOperationCount);
        Assert.True(receipt.HasDirectChanges);
        var activity = Assert.Single(listener.Activities);
        Assert.Equal("graph.mutation.group", activity.OperationName);
        Assert.Equal("completed", activity.GetTagItem("graph.outcome"));
        Assert.Single(listener.Measurements, item => item.Name == GraphTelemetry.OperationsInstrumentName);
    }

    /// <summary>Explicit inspection is an observable operation; constructing its description is not.</summary>
    [Fact]
    public async Task ValidateAsync_PublicValidation_EmitsTheActualMaintenanceOperationOnly()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await GraphTelemetryDatabase.CreateAsync(cancellationToken);
        await using var transaction = await database.Context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        using var listener = new GraphTelemetryProbe();
        var maintenance = database.Scope.Maintenance();
        var beforeExecution = listener.Activities.Count;

        // Act
        var result = await maintenance.ValidateAsync(cancellationToken);

        // Assert
        Assert.Equal(0, beforeExecution);
        Assert.True(result.IsValid);
        var activity = Assert.Single(listener.Activities);
        Assert.Equal("graph.maintenance.validate", activity.OperationName);
        Assert.Equal("completed", activity.GetTagItem("graph.outcome"));
    }

    /// <summary>A failed Activity start restores the Host context before actual native query work begins.</summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task ContainsNodeAsync_ThrowingCallbacks_DoNotChangeNativeQueryContextOrResult(
        bool failStarted,
        bool failStopped
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await GraphTelemetryDatabase.CreateAsync(cancellationToken);
        await using var transaction = await database.Context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        using var host = new Activity("Host native query").Start();
        using var listener = new GraphTelemetryProbe();
        using var failing = new GraphTelemetryThrowingListener(failStarted, failStopped);
        database.Commands.ActivityNames.Clear();

        // Act
        var found = await database.Scope.ContainsNodeAsync(1, cancellationToken);

        // Assert
        Assert.True(found);
        Assert.Same(host, Activity.Current);
        Assert.NotEmpty(database.Commands.ActivityNames);
        Assert.All(
            database.Commands.ActivityNames,
            name =>
                Assert.Equal(
                    failStarted
                        ? "Host native query"
                        : "graph.query.contains_node",
                    name));

        Assert.NotNull(failing.Started);
        Assert.Same(failing.Started, failing.Stopped);
        Assert.True(failing.Started.IsStopped);
        Assert.Same(transaction, database.Context.Database.CurrentTransaction);
    }

    /// <summary>Resumed stream work and early cleanup retain their parent despite failing listener callbacks.</summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task MoveNextAsync_ThrowingCallbacks_PreserveStreamAndConsumerContexts(
        bool failStarted,
        bool failStopped
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await GraphTelemetryDatabase.CreateAsync(cancellationToken);
        await using var transaction = await database.Context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        using var host = new Activity("Host stream consumer").Start();
        using var listener = new GraphTelemetryProbe();
        using var failing = new GraphTelemetryThrowingListener(failStarted, failStopped);
        var reader = database
            .Scope
            .Nodes
            .AsAsyncEnumerable(cancellationToken)
            .GetAsyncEnumerator(cancellationToken);

        database.Commands.ActivityNames.Clear();

        // Act
        var first = await reader.MoveNextAsync();
        var firstPause = Activity.Current;
        var second = await reader.MoveNextAsync();
        var secondPause = Activity.Current;
        await reader.DisposeAsync();

        // Assert
        Assert.True(first);
        Assert.True(second);
        Assert.Same(host, firstPause);
        Assert.Same(host, secondPause);
        Assert.Same(host, Activity.Current);
        Assert.NotEmpty(database.Commands.ActivityNames);
        Assert.All(
            database.Commands.ActivityNames,
            name =>
                Assert.Equal(
                    failStarted
                        ? "Host stream consumer"
                        : "graph.query.stream",
                    name));

        Assert.NotNull(failing.Started);
        Assert.Same(failing.Started, failing.Stopped);
        Assert.True(failing.Started.IsStopped);
    }
}
