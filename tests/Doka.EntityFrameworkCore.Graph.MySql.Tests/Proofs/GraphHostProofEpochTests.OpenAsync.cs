namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostProofEpochTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task OpenAsync_AnExplicitChildLoan_RetainsTheParentGateAndReleasesOnlyItsActualRental(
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
        await using var childHost = await child.Database.UseTransactionAsync(
            host.GetDbTransaction(),
            cancellationToken);

        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            context
                .Graph<NativeDirectedGraph>()
                .InGraph(7)
                .Binding,
            execution,
            facts,
            cancellationToken);

        await GraphMutationProtectionFixture.ProtectAsync(frame, cancellationToken);
        var authority = MySqlGraphSessionLease.PeekAuthority(frame.Lease.NativeConnection)!;
        var childRental = GraphContextRental.Capture(child, child.Model);
        using var participant = authority.Join(frame.Lease, childRental);
        var state = child.GetService<GraphHostProofScopeState>();
        state.BindNativeParticipation(participant);
        var nativeFrame = frame.NativeFrame!;
        using var first = nativeFrame.BeginEfChild(participant);

        // Act
        var effectsBeforeAnyChildCommand = facts.EffectsMayHaveDispatched;
        var blockedDuringFirst = await Record.ExceptionAsync(async () => await MySqlGraphSessionLease.OpenAsync(
            childRental,
            execution,
            child.GetService<IRelationalConnection>()
                .CurrentTransaction,
            cancellationToken));

        await child.Database.ExecuteSqlRawAsync("SELECT 1", cancellationToken);

        // WHY: The Act phase deliberately closes first before using var second =
        // nativeFrame.BeginEfChild(participant); and the subsequent native-state/cleanup assertions; the using
        // declaration remains a failure-path owner if the Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        first.Dispose();
        using var second = nativeFrame.BeginEfChild(participant);

        // WHY: The Act phase deliberately closes first before var blockedDuringSecond = await
        // Record.ExceptionAsync(async () => and the subsequent native-state/cleanup assertions; the using declaration
        // remains a failure-path owner if the Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        first.Dispose();
        var blockedDuringSecond = await Record.ExceptionAsync(async () => await MySqlGraphSessionLease.OpenAsync(
            childRental,
            execution,
            child.GetService<IRelationalConnection>()
                .CurrentTransaction,
            cancellationToken));

        // WHY: Release second before the following parent proof/frame finalization
        // (state.ReleaseNativeParticipation(participant);); otherwise retained child ownership changes the tested
        // completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        second.Dispose();
        state.ReleaseNativeParticipation(participant);
        await frame.CompleteAsync(cancellationToken);

        // WHY: The Act phase deliberately closes frame before await using var after = await
        // MySqlGraphSessionLease.OpenAsync( and the subsequent native-state/cleanup assertions; the using declaration
        // remains a failure-path owner if the Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        await using var after = await MySqlGraphSessionLease.OpenAsync(
            childRental,
            execution,
            child.GetService<IRelationalConnection>()
                .CurrentTransaction,
            cancellationToken);

        after.ValidateNativeTransaction();

        // WHY: The Act phase deliberately closes after before await host.RollbackAsync(cancellationToken); and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await after.DisposeAsync();
        await host.RollbackAsync(cancellationToken);

        // Assert
        Assert.True(effectsBeforeAnyChildCommand);
        Assert.Equal(
            GraphQueryFailureReason.OverlappingOperation,
            Assert.IsType<GraphQueryException>(blockedDuringFirst)
                .Reason);

        Assert.Equal(
            GraphQueryFailureReason.OverlappingOperation,
            Assert.IsType<GraphQueryException>(blockedDuringSecond)
                .Reason);

        Assert.True(facts.EffectsMayHaveDispatched);
        Assert.True(facts.CompletionValidated);
        Assert.True(facts.GatesReleased);
        Assert.Empty(facts.CleanupFailures);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
