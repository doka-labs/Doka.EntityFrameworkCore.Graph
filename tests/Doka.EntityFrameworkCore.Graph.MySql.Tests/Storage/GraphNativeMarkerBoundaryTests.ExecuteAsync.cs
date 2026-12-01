namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeMarkerBoundaryTests
{
    /// <summary>Rejects a forgotten first protection producer before any original command dispatch.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ExecuteAsync_OpeningAlone_DoesNotCreateAMarkerOrAdmitOriginalEffects(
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
        var error = await Record.ExceptionAsync(async () => await MySqlGraphCommand.ExecuteAsync(
            scope.Lease,
            execution,
            "INSERT INTO `NativeGraphs` (`Id`) VALUES (702)",
            null,
            cancellationToken));

        var commands = database.Probe.Commands.ToArray();
        await scope.CompensateAsync(
            error ?? throw new InvalidOperationException("The first effect was admitted."),
            cancellationToken);

        // WHY: The Act phase deliberately closes scope before var rows = await ScalarAsync( and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        var rows = await ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `NativeGraphs` WHERE `Id` = 702",
            cancellationToken);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(error)
                .Reason);

        Assert.False(facts.ProtectionEstablished);
        Assert.False(facts.MarkerCreationAttempted);
        Assert.False(facts.MarkerCreated);
        Assert.False(facts.HasQualifiedRollbackMarker);
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.DoesNotContain(commands, command => command.Sql.StartsWith("INSERT ", StringComparison.Ordinal));
        Assert.Equal(0L, rows);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
