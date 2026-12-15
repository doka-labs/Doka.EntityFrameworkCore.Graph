namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeMarkerBoundaryTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Retains the actual scope while fresh qualification of another protected table is suspended.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ProtectAsync_SuspendedTableQualification_CannotReleaseGatesOrAdmitAnEarlierReadyMarkerEffect(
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

        var suspended = new SuspendedTableFacts();
        await using var context = database.CreateContext(interceptor: suspended);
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

        var metadata = context.Model.FindEntityType(typeof(NativeNode))
            ?? throw new InvalidOperationException("The second actual source table is absent.");

        var key = metadata.FindProperty(nameof(NativeNode.StorageId))
            ?? throw new InvalidOperationException("The actual second-table locator is absent.");

        var table = new MySqlGraphMutationTable(metadata, context.GetService<ISqlGenerationHelper>());

        // Act
        await ProtectAsync(scope, context, cancellationToken);
        var pending = Record
            .ExceptionAsync(async () =>
            {
                var read = await ReadClosedAsync(

                    // WHY: This probe races disposal against a pending read and joins every actor before final
                    // resource teardown.
                    // ReSharper disable once AccessToDisposedClosure
                    scope,
                    table,
                    new Dictionary<IProperty, object?> { [key] = 999L },
                    cancellationToken);

                suspended.Armed = true;
                await read.CompleteAsync(cancellationToken);
            })
            .AsTask();

        await suspended.Entered.Task.WaitAsync(cancellationToken);
        var disposal = Record

            // WHY: This probe races disposal against a pending read and joins every actor before final resource
            // teardown.
            // WHY: The Act phase deliberately closes scope before .AsTask(); and the subsequent native-state/cleanup
            // assertions; the using declaration remains a failure-path owner if the Act phase throws.
            // ReSharper disable once AccessToDisposedClosure
            // ReSharper disable once DisposeOnUsingVariable
            .ExceptionAsync(async () => await scope.DisposeAsync())
            .AsTask();

        var effect = Record
            .ExceptionAsync(async () => await MySqlGraphCommand.ExecuteAsync(

                // WHY: This probe races disposal against a pending read and joins every actor before final resource
                // teardown.
                // ReSharper disable once AccessToDisposedClosure
                scope.Lease,
                execution,
                "INSERT INTO `NativeGraphs` (`Id`) VALUES (702)",
                null,
                cancellationToken))
            .AsTask();

        var disposalCompleted = disposal.IsCompleted;
        var effectCompleted = effect.IsCompleted;
        var gatesReleased = facts.GatesReleased;
        suspended.Release.TrySetResult(true);
        var metadataFailure = await pending;
        var disposalFailure = await disposal;
        var effectFailure = await effect;

        if (metadataFailure is null
            && !facts.GatesReleased)
        {
            await scope.CompleteAsync(cancellationToken);
        }

        // WHY: The Act phase deliberately closes scope before await host.RollbackAsync(cancellationToken); and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        await host.RollbackAsync(cancellationToken);

        // Assert
        Assert.True(disposalCompleted);
        Assert.True(effectCompleted);
        Assert.False(gatesReleased);
        Assert.IsType<InvalidOperationException>(disposalFailure);
        Assert.IsType<GraphMutationRejectedException>(effectFailure);
        Assert.Null(metadataFailure);
        Assert.True(facts.CompletionValidated);
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
