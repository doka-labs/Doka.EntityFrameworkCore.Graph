namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostProofEpochTests
{
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ObserveMarker_AStaleMarkerObservation_CannotUnmarkANewActualMarkerInvocation(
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
        var observation = frame.NativeFrame!;
        var first = observation.ObserveMarker();
        await host.CreateSavepointAsync("graph_owned_epoch_point", cancellationToken);
        first.Dispose();

        // Act
        using var current = observation.ObserveMarker();
        first.Dispose();
        await host.RollbackToSavepointAsync("graph_owned_epoch_point", cancellationToken);
        await host.ReleaseSavepointAsync("graph_owned_epoch_point", cancellationToken);

        // WHY: Release current before the following parent proof/frame finalization (var validation =
        // Record.Exception(() => frame.Validate(cancellationToken));); otherwise retained child ownership changes the
        // tested completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        current.Dispose();

        // WHY: Record.Exception invokes this check synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var validation = Record.Exception(() => frame.Validate(cancellationToken));
        await frame.CompleteAsync(cancellationToken);

        // WHY: The Act phase deliberately closes frame before await host.RollbackAsync(cancellationToken); and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        await host.RollbackAsync(cancellationToken);

        // Assert
        Assert.Null(validation);
        Assert.True(facts.CompletionValidated);
        Assert.True(facts.GatesReleased);
        Assert.Empty(facts.CleanupFailures);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
