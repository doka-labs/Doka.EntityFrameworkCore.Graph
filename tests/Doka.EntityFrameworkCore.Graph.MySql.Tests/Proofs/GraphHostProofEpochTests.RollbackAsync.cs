namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostProofEpochTests
{
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task RollbackAsync_An_EmptyIndexContextStillRetiresAnExistingSharedNativeEpoch(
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
        var connection = context.Database.GetDbConnection();
        var original = MySqlGraphSessionLease.PeekAuthority(connection);
        var completingOptions = new DbContextOptionsBuilder<NativeContext>();
        database.ConfigureOptions(completingOptions, false, true);
        MySqlGraphHostProofTransactionObserver.Configure(completingOptions);

        // WHY: The database fixture is selected. Its CreateContext would reuse that selection
        // instead of exercising completion from the genuinely different unselected Host model.
        await using var completing = new NativeContext(completingOptions.Options)
        {
            Configuration = NativeGraphDefinitions.ConfigureScalar,
            EngineVersion = database.Target.ServerVersion,
        };

        database.TrackContext(completing);
        completing.Database.SetDbConnection(connection, contextOwnsConnection: false);
        await using var attached = await completing.Database.UseTransactionAsync(
            host.GetDbTransaction(),
            cancellationToken);

        var empty = completing.GetService<GraphHostProofScopeState>()
            .Index.IsEmpty;

        // Act
        await attached!.RollbackAsync(cancellationToken);
        var after = MySqlGraphSessionLease.PeekAuthority(connection);

        // Assert
        Assert.True(empty);
        var authority = Assert.IsType<MySqlGraphHostProofAuthority>(original);
        Assert.Same(authority, after);
        Assert.True(authority.IsRetired);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task RollbackAsync_ANewTransactionOnTheSame_OpenSessionHasADistinctNativeEpoch(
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
        await context.Database.OpenConnectionAsync(cancellationToken);
        var connection = (MySqlConnection)context.Database.GetDbConnection();
        var serverThread = connection.ServerThread;
        await using var first = await context.Database.BeginTransactionAsync(cancellationToken);
        var original = MySqlGraphSessionLease.PeekAuthority(connection);

        // Act
        await first.RollbackAsync(cancellationToken);

        // WHY: Ending first precedes the next host-wrapper/context/visibility action (await using var second = await
        // context.Database.BeginTransactionAsync(cancellationToken);); this native identity transition is part of the
        // assertion, while using remains exception-safe fallback.
        // ReSharper disable once DisposeOnUsingVariable
        await first.DisposeAsync();
        await using var second = await context.Database.BeginTransactionAsync(cancellationToken);
        var next = MySqlGraphSessionLease.PeekAuthority(connection);
        var unchangedThread = connection.ServerThread;
        var liveBeforeAbort = next?.IsRetired;
        await second.RollbackAsync(cancellationToken);
        await context.Database.CloseConnectionAsync();

        // Assert
        Assert.Equal(serverThread, unchangedThread);
        var oldEpoch = Assert.IsType<MySqlGraphHostProofAuthority>(original);
        var newEpoch = Assert.IsType<MySqlGraphHostProofAuthority>(next);
        Assert.NotSame(oldEpoch, newEpoch);
        Assert.NotSame(oldEpoch.Transaction, newEpoch.Transaction);
        Assert.True(oldEpoch.IsRetired);
        Assert.False(liveBeforeAbort);
        Assert.True(newEpoch.ObservedEfBirth);
        Assert.True(newEpoch.IsRetired);
    }
}
