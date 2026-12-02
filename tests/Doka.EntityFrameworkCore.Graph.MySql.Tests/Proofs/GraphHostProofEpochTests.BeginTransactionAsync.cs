namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostProofEpochTests
{
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task BeginTransactionAsync_EmptyModelIndex_DoesNotCreateANativeEpoch(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        var connection = context.Database.GetDbConnection();

        // Act
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var authority = MySqlGraphSessionLease.PeekAuthority(connection);
        await host.RollbackAsync(cancellationToken);

        // Assert
        Assert.Null(authority);
        Assert.Null(MySqlGraphSessionLease.PeekAuthority(connection));
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(ExecutionModes))]
    public async Task BeginTransactionAsync_SelectedFirstBegin_IsObservedBeforeAnyTypedGraphAccess(
        string target,
        bool asynchronous
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureSelected,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = CreateContext(database);
        var connection = context.Database.GetDbConnection();

        // Act
        await using var host = asynchronous
            ? await context.Database.BeginTransactionAsync(cancellationToken)

            // WHY: The theory independently qualifies synchronous transaction-birth callbacks.
            // ReSharper disable once MethodHasAsyncOverloadWithCancellation
            : context.Database.BeginTransaction();

        var authority = MySqlGraphSessionLease.PeekAuthority(connection);
        var beforeCompletion = authority?.IsRetired;

        if (asynchronous)
        {
            await host.RollbackAsync(cancellationToken);
        }
        else
        {
            // WHY: The selected synchronous branch must qualify synchronous transaction-completion callbacks.
            // ReSharper disable once MethodHasAsyncOverloadWithCancellation
            host.Rollback();
        }

        // Assert
        var actual = Assert.IsType<MySqlGraphHostProofAuthority>(authority);
        Assert.True(actual.ObservedEfBirth);
        Assert.False(beforeCompletion);
        Assert.Same(host.GetDbTransaction(), actual.Transaction);
        Assert.True(actual.IsRetired);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(ExecutionModes))]
    public async Task BeginTransactionAsync_FinalBridge_PreservesPriorHostCallbacksAndObservesActualSuppression(
        string target,
        bool suppress
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureSelected,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var observer = new HostBeginObserver();
        await using var context = CreateContext(database, observer);
        await context.Database.OpenConnectionAsync(cancellationToken);
        var connection = (MySqlConnection)context.Database.GetDbConnection();
        await using var native = suppress
            ? await connection.BeginTransactionAsync(cancellationToken)
            : null;

        observer.Replacement = native;

        // Act
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var authority = MySqlGraphSessionLease.PeekAuthority(connection);
        await host.RollbackAsync(cancellationToken);
        await context.Database.CloseConnectionAsync();

        // Assert
        var actual = Assert.IsType<MySqlGraphHostProofAuthority>(authority);
        Assert.Equal(!suppress, actual.ObservedEfBirth);
        Assert.Equal(1, observer.Starts);
        Assert.Equal(1, observer.Started);
        Assert.True(actual.IsRetired);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task BeginTransactionAsync_ALaterHostTransactionCallback_LeavesBirthUnknown(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureSelected,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var observer = new HostBeginObserver();
        await using var context = CreateContext(database, observer, trailing: true);
        var connection = context.Database.GetDbConnection();

        // Act
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var authority = MySqlGraphSessionLease.PeekAuthority(connection);
        await host.RollbackAsync(cancellationToken);

        // Assert
        var actual = Assert.IsType<MySqlGraphHostProofAuthority>(authority);
        Assert.False(actual.ObservedEfBirth);
        Assert.Equal(1, observer.Starts);
        Assert.Equal(1, observer.Started);
        Assert.True(actual.IsRetired);
    }
}
