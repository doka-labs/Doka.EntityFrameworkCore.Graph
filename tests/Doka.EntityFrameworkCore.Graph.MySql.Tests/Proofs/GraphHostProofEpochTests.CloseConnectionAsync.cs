namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostProofEpochTests
{
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CloseConnectionAsync_ActualEfConnection_CloseRetiresTheExistingEpochAndRejectsItsMembership(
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
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        await using var lease = await MySqlGraphSessionLease.OpenAsync(
            GraphContextRental.Capture(context, context.Model),
            execution,
            host,
            cancellationToken);

        var authority = MySqlGraphSessionLease.PeekAuthority(lease.NativeConnection)!;
        using var membership = authority.Join(lease, GraphContextRental.Capture(context, context.Model));

        // WHY: The explicit release of lease creates the expired/released-owner state tested by the following
        // operation (await host.RollbackAsync(cancellationToken);); automatic scope cleanup occurs too late.
        // ReSharper disable once DisposeOnUsingVariable
        await lease.DisposeAsync();
        await host.RollbackAsync(cancellationToken);

        // WHY: Ending host precedes the next host-wrapper/context/visibility action (await
        // context.Database.CloseConnectionAsync();); this native identity transition is part of the assertion, while
        // using remains exception-safe fallback.
        // ReSharper disable once DisposeOnUsingVariable
        await host.DisposeAsync();

        // Act
        await context.Database.CloseConnectionAsync();
        var rejected = Record.Exception(membership.Validate);
        var state = context.Database.GetDbConnection()
            .State;

        // Assert
        Assert.True(authority.IsRetired);
        Assert.Equal(ConnectionState.Closed, state);
        Assert.IsType<GraphQueryException>(rejected);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
