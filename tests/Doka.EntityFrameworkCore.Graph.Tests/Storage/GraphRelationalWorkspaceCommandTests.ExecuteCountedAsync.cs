namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphRelationalWorkspaceCommandTests
{
    /// <summary>
    /// Uses real native DML completion and independent builtin COUNT before and after small real changes.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExecuteCountedAsync_NativeCompletionAndCounts_ProveAppendAndDrain(
        bool append
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await NativeFixture.OpenAsync(cancellationToken);
        var cardinality = new GraphRelationalWorkspaceCardinality(CountSql, (long)int.MaxValue + 1, 3, append);
        long? published = null;
        var text = append
            ? "INSERT INTO \"CountRows\" (\"Id\") VALUES (4),(5)"
            : "DELETE FROM \"CountRows\"";

        // Act
        await GraphRelationalWorkspaceCommand.ExecuteCountedAsync(
            fixture.Session,
            fixture.Execution,
            text,
            [],
            cardinality,
            count => published = count,
            cancellationToken);

        var actual = await fixture.CountAsync(cancellationToken);

        // Assert
        Assert.Equal(
            append
                ? 2L
                : 3L,
            published);

        Assert.Equal(
            append
                ? 5L
                : 0L,
            actual);

        fixture.Session.Validate(fixture.Execution, cancellationToken);
        Assert.Same(fixture.Transaction, fixture.Context.Database.CurrentTransaction);
    }

    /// <summary>Tracked-count drift is discovered before native deletion and cannot clear another population.</summary>
    [Fact]
    public async Task ExecuteCountedAsync_NativeCountDrift_PreventsMutationDispatch()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await NativeFixture.OpenAsync(cancellationToken);
        var cardinality = new GraphRelationalWorkspaceCardinality(CountSql, long.MaxValue, 4, false);
        var published = false;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
            await GraphRelationalWorkspaceCommand.ExecuteCountedAsync(
                fixture.Session,
                fixture.Execution,
                "DELETE FROM \"CountRows\"",
                [],
                cardinality,
                _ => published = true,
                cancellationToken));

        var actual = await fixture.CountAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.SessionChanged,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.False(published);
        Assert.Equal(3L, actual);
        fixture.Session.Validate(fixture.Execution, cancellationToken);
    }

    /// <summary>A successful native command alone cannot fabricate proof that the declared drain occurred.</summary>
    [Fact]
    public async Task ExecuteCountedAsync_CompletedCommandWithoutTheRequiredEffect_IsRejected()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await NativeFixture.OpenAsync(cancellationToken);
        var cardinality = new GraphRelationalWorkspaceCardinality(CountSql, long.MaxValue, 3, false);
        var published = false;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
            await GraphRelationalWorkspaceCommand.ExecuteCountedAsync(
                fixture.Session,
                fixture.Execution,
                "UPDATE \"CountRows\" SET \"Id\"=\"Id\"",
                [],
                cardinality,
                _ => published = true,
                cancellationToken));

        var actual = await fixture.CountAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.SessionChanged,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.False(published);
        Assert.Equal(3L, actual);
    }

    /// <summary>
    /// Preserves an actual native execution failure rather than replacing it with a post-count result.
    /// </summary>
    [Fact]
    public async Task ExecuteCountedAsync_NativeStatementFailure_PreventsCompletionPublication()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await NativeFixture.OpenAsync(cancellationToken);
        var cardinality = new GraphRelationalWorkspaceCardinality(CountSql, long.MaxValue, 3, false);
        var published = false;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
            await GraphRelationalWorkspaceCommand.ExecuteCountedAsync(
                fixture.Session,
                fixture.Execution,
                "DELETE FROM \"MissingNativeCountTable\"",
                [],
                cardinality,
                _ => published = true,
                cancellationToken));

        var actual = await fixture.CountAsync(cancellationToken);

        // Assert
        Assert.Equal(
            1,
            Assert.IsType<SqliteException>(failure)
                .SqliteErrorCode);

        Assert.False(published);
        Assert.Equal(3L, actual);
        fixture.Session.Validate(fixture.Execution, cancellationToken);
    }

    /// <summary>Cancellation before dispatch leaves the actual native population unchanged.</summary>
    [Fact]
    public async Task ExecuteCountedAsync_Canceled_ForwardCountDoesNotDispatchMutation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await NativeFixture.OpenAsync(cancellationToken);
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        await canceled.CancelAsync();
        var cardinality = new GraphRelationalWorkspaceCardinality(CountSql, long.MaxValue, 3, false);

        // Act
        var failure = await Record.ExceptionAsync(async () =>
            await GraphRelationalWorkspaceCommand.ExecuteCountedAsync(
                fixture.Session,
                fixture.Execution,
                "DELETE FROM \"CountRows\"",
                [],
                cardinality,
                null,
                canceled.Token));

        var actual = await fixture.CountAsync(cancellationToken);

        // Assert
        Assert.Equal(
            canceled.Token,
            Assert.IsType<OperationCanceledException>(failure, exactMatch: false)
                .CancellationToken);

        Assert.Equal(3L, actual);
        fixture.Session.Validate(fixture.Execution, cancellationToken);
    }

    /// <summary>Publishes actual native completion before cancellation following the native dispatch escapes.</summary>
    [Fact]
    public async Task ExecuteCountedAsync_CancellationDuringActualNativeDelete_RetainsTheCompletedCount()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var forward = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        await using var fixture = await NativeFixture.OpenAsync(forward.Token);
        var native = (SqliteConnection)fixture.Context.Database.GetDbConnection();
        native.CreateFunction(
            "cancel_native_forward",
            () =>
            {
                // WHY: The fixture disposes its SQLite connection before the outer cancellation source and its callback
                // state.
                // ReSharper disable once AccessToDisposedClosure
                forward.Cancel();

                return 0;
            });

        await fixture.Context.Database.ExecuteSqlRawAsync(
            """
            CREATE TEMP TRIGGER cancel_after_delete AFTER DELETE ON "CountRows"
            BEGIN
                SELECT cancel_native_forward();
            END
            """,
            cancellationToken);

        var cardinality = new GraphRelationalWorkspaceCardinality(CountSql, long.MaxValue, 3, false);
        long? published = null;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
            await GraphRelationalWorkspaceCommand.ExecuteCountedAsync(
                fixture.Session,
                fixture.Execution,
                "DELETE FROM \"CountRows\"",
                [],
                cardinality,
                count => published = count,
                forward.Token));

        var actual = await fixture.CountAsync(cancellationToken);

        // Assert
        Assert.Equal(
            forward.Token,
            Assert.IsType<OperationCanceledException>(failure, exactMatch: false)
                .CancellationToken);

        Assert.Equal(3L, published);
        Assert.Equal(0L, actual);
        fixture.Session.ValidateCleanup(cancellationToken);
        Assert.Same(fixture.Transaction, fixture.Context.Database.CurrentTransaction);
    }

    /// <summary>Cleanup uses its independent native lifetime after the forward operation was canceled.</summary>
    [Fact]
    public async Task ExecuteCountedAsync_CountedCleanup_RetainsTheNativeOwnerAfterForwardCancellation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var forward = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        await using var fixture = await NativeFixture.OpenAsync(forward.Token);

        // WHY: Keep the controlled cancellation point synchronous before observing or releasing the paused read and
        // its ownership state.
        // ReSharper disable once MethodHasAsyncOverload
        forward.Cancel();
        var cardinality = new GraphRelationalWorkspaceCardinality(CountSql, long.MaxValue, 3, false);
        long? published = null;

        // Act
        await GraphRelationalWorkspaceCommand.ExecuteCountedAsync(
            fixture.Session,
            fixture.Execution,
            "DELETE FROM \"CountRows\"",
            [],
            cardinality,
            count => published = count,
            cancellationToken,
            cleanup: true);

        var actual = await fixture.CountAsync(cancellationToken);

        // Assert
        Assert.Equal(3L, published);
        Assert.Equal(0L, actual);
        fixture.Session.ValidateCleanup(cancellationToken);
        Assert.Same(fixture.Transaction, fixture.Context.Database.CurrentTransaction);
    }
}
