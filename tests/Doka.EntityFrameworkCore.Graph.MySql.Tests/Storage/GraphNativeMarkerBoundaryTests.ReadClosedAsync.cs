namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeMarkerBoundaryTests
{
    /// <summary>Rejects a direct Scope call that skips post-read actual physical-table qualification.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ReadClosedAsync_AClosedReader_CannotBypassItsOwnPostReadTableQualification(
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
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            context
                .Graph<NativeDirectedGraph>()
                .InGraph(702L)
                .Binding,
            execution,
            facts,
            cancellationToken);

        // Act
        var read = await ReadClosedAsync(scope, context, cancellationToken);
        var error = await Record.ExceptionAsync(async ()
            => await scope.EstablishRollbackMarkerAsync(read, cancellationToken));

        var protectionEstablished = facts.ProtectionEstablished;
        var markerCreationAttempted = facts.MarkerCreationAttempted;
        var hasQualifiedRollbackMarker = facts.HasQualifiedRollbackMarker;
        var effectsMayHaveDispatched = facts.EffectsMayHaveDispatched;

        // WHY: This control deliberately leaves its closed producer uncompleted. The rejection facts are captured
        // before returning that exact abandoned owner for scope compensation.
        var primary = error ?? new InvalidOperationException("Close the unqualified marker control.");
        primary = await MySqlGraphMutationCleanup.DisposeAsync(facts, read, primary) ?? primary;
        await scope.CompensateAsync(primary, cancellationToken);

        // WHY: The Act phase deliberately closes scope before await host.RollbackAsync(cancellationToken); and
        // the subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if
        // the Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        await host.RollbackAsync(cancellationToken);

        // Assert
        Assert.IsType<GraphMutationRejectedException>(error);
        Assert.False(protectionEstablished);
        Assert.False(markerCreationAttempted);
        Assert.False(hasQualifiedRollbackMarker);
        Assert.False(effectsMayHaveDispatched);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>A qualified receipt is consumed once; retry cannot issue metadata or marker work again.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ReadClosedAsync_ACompletedReadReceipt_CannotBeReplayedOrRepeatNativeQualification(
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
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            context
                .Graph<NativeDirectedGraph>()
                .InGraph(702L)
                .Binding,
            execution,
            facts,
            cancellationToken);

        using var observation = database.Probe.Observe();

        // Act
        var read = await ReadClosedAsync(scope, context, cancellationToken);
        await read.CompleteAsync(cancellationToken);
        var beforeReplay = database.Probe.Commands.Count;
        var replay = await Record.ExceptionAsync(async () => await read.CompleteAsync(cancellationToken));
        var afterReplay = database.Probe.Commands.Count;
        await scope.CompleteAsync(cancellationToken);

        // WHY: The Act phase deliberately closes scope before await host.RollbackAsync(cancellationToken); and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        await host.RollbackAsync(cancellationToken);

        // Assert
        Assert.IsType<GraphMutationRejectedException>(replay);
        Assert.Equal(beforeReplay, afterReplay);
        Assert.True(facts.HasQualifiedRollbackMarker);
        Assert.True(facts.MarkerReleased);
        Assert.True(facts.CompletionValidated);
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
