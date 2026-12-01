namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostProofEpochTests
{
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task DisposeAsync_Pool_ReturnDetachesTheOldParticipationBeforeTheSameContextIsRentedAgain(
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

        var options = new DbContextOptionsBuilder<PoolEpochContext>();
        database.ConfigureOptions(options, false, true);
        MySqlGraphHostProofTransactionObserver.Configure(options);
        var pool = new PooledDbContextFactory<PoolEpochContext>(options.Options, 1);
        var original = await pool.CreateDbContextAsync(cancellationToken);
        database.TrackContext(original);
        var originalRental = GraphContextRental.Capture(original, original.Model);
        await using var host = await original.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        await using var lease = await MySqlGraphSessionLease.OpenAsync(
            originalRental,
            execution,
            host,
            cancellationToken);

        var authority = MySqlGraphSessionLease.PeekAuthority(lease.NativeConnection)!;
        var oldParticipation = authority.Join(lease, originalRental);
        original
            .GetService<GraphHostProofScopeState>()
            .BindNativeParticipation(oldParticipation);

        // WHY: The Act phase deliberately closes lease before await host.RollbackAsync(cancellationToken); and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await lease.DisposeAsync();
        await host.RollbackAsync(cancellationToken);

        // WHY: Ending host precedes the next host-wrapper/context/visibility action (await original.DisposeAsync(););
        // this native identity transition is part of the assertion, while using remains exception-safe fallback.
        // ReSharper disable once DisposeOnUsingVariable
        await host.DisposeAsync();

        // Act
        await original.DisposeAsync();
        await using var rented = await pool.CreateDbContextAsync(cancellationToken);
        var oldRentalError = Record.Exception(originalRental.Validate);
        var oldParticipationError = Record.Exception(oldParticipation.Validate);
        await using var nextHost = await rented.Database.BeginTransactionAsync(cancellationToken);
        var nextRental = GraphContextRental.Capture(rented, rented.Model);
        await using var nextLease = await MySqlGraphSessionLease.OpenAsync(
            nextRental,
            execution,
            nextHost,
            cancellationToken);

        var nextAuthority = MySqlGraphSessionLease.PeekAuthority(nextLease.NativeConnection)!;
        using var nextParticipation = nextAuthority.Join(nextLease, nextRental);
        rented
            .GetService<GraphHostProofScopeState>()
            .BindNativeParticipation(nextParticipation);

        oldParticipation.Dispose();
        var nextValidation = Record.Exception(nextParticipation.Validate);
        rented
            .GetService<GraphHostProofScopeState>()
            .ReleaseNativeParticipation(nextParticipation);

        // WHY: The Act phase deliberately closes nextLease before await nextHost.RollbackAsync(cancellationToken);
        // and the subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if
        // the Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await nextLease.DisposeAsync();
        await nextHost.RollbackAsync(cancellationToken);

        // Assert
        Assert.Same(original, rented);
        Assert.Equal(
            GraphErrorCode.LifetimeExpired,
            Assert.IsType<GraphException>(oldRentalError)
                .Code);

        Assert.Equal(
            nameof(MySqlGraphHostProofAuthority.Participation),
            Assert.IsType<ObjectDisposedException>(oldParticipationError)
                .ObjectName);

        Assert.Null(nextValidation);
        Assert.NotSame(authority, nextAuthority);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task DisposeAsync_NormalBorrowingContextDisposal_DetachesOnlyItsNativeParticipation(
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

        await using var context = CreateContext(database);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        await using var child = CreateContext(database);
        child.Database.SetDbConnection(context.Database.GetDbConnection(), contextOwnsConnection: false);
        await using var attached = await child.Database.UseTransactionAsync(host.GetDbTransaction(), cancellationToken);
        var rental = GraphContextRental.Capture(context, context.Model);
        var childRental = GraphContextRental.Capture(child, child.Model);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        await using var lease = await MySqlGraphSessionLease.OpenAsync(rental, execution, host, cancellationToken);
        var authority = MySqlGraphSessionLease.PeekAuthority(lease.NativeConnection)!;
        var old = authority.Join(lease, childRental);
        child
            .GetService<GraphHostProofScopeState>()
            .BindNativeParticipation(old);

        // WHY: The Act phase deliberately closes lease before await child.DisposeAsync(); and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        await lease.DisposeAsync();

        // Act
        // WHY: Ending child precedes the next host-wrapper/context/visibility action (var detached =
        // Record.Exception(old.Validate);); this native identity transition is part of the assertion, while using
        // remains exception-safe fallback.
        // ReSharper disable once DisposeOnUsingVariable
        await child.DisposeAsync();
        var detached = Record.Exception(old.Validate);
        var parentStillCurrent = !authority.IsRetired;
        await using var next = await MySqlGraphSessionLease.OpenAsync(rental, execution, host, cancellationToken);
        using var parent = authority.Join(next, rental);
        old.Dispose();
        var parentValidation = Record.Exception(parent.Validate);

        // WHY: The Act phase deliberately closes next before await host.RollbackAsync(cancellationToken); and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await next.DisposeAsync();
        await host.RollbackAsync(cancellationToken);

        // Assert
        Assert.Equal(
            nameof(MySqlGraphHostProofAuthority.Participation),
            Assert.IsType<ObjectDisposedException>(detached)
                .ObjectName);

        Assert.True(parentStillCurrent);
        Assert.Null(parentValidation);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task DisposeAsync_RawNativeTransactionDisposal_IsRejectedAndRetiresOnTheNextActualUse(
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

        await using var context = CreateContext(database);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var native = host.GetDbTransaction();
        var rental = GraphContextRental.Capture(context, context.Model);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        await using var lease = await MySqlGraphSessionLease.OpenAsync(rental, execution, host, cancellationToken);
        var authority = MySqlGraphSessionLease.PeekAuthority(lease.NativeConnection)!;
        using var participation = authority.Join(lease, rental);

        // WHY: The explicit release of lease creates the expired/released-owner state tested by the following
        // operation (await native.DisposeAsync();); automatic scope cleanup occurs too late.
        // ReSharper disable once DisposeOnUsingVariable
        await lease.DisposeAsync();

        // Act
        // WHY: Raw ADO disposal has no public EF transaction-disposed callback. The next actual
        // use must validate native identity instead of claiming an immediate notification.
        await native.DisposeAsync();
        var retiredBeforeUse = authority.IsRetired;
        using var observations = database.Probe.Observe();
        var rejection = Record.Exception(participation.Validate);
        var commands = database.Probe.Commands;
        var retiredAfterUse = authority.IsRetired;

        // WHY: Ending host precedes the next host-wrapper/context/visibility action
        // (Assert.False(retiredBeforeUse);); this native identity transition is part of the assertion, while using
        // remains exception-safe fallback.
        // ReSharper disable once DisposeOnUsingVariable
        await host.DisposeAsync();

        // Assert
        Assert.False(retiredBeforeUse);
        Assert.IsType<GraphQueryException>(rejection);
        Assert.True(retiredAfterUse);
        Assert.Empty(commands);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
