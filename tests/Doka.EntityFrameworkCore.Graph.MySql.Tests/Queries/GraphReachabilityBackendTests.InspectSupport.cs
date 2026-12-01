namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphReachabilityBackendTests
{
    /// <summary>Retains an opaque expression as an unproved translation prerequisite without evaluating it.</summary>
    /// <param name="target">The selected MariaDB target.</param>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task InspectSupport_OpaqueAdmissionTranslation_IsConditionalAndInspectionInvokesNoUserCodeOrIo(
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
        var opaque = new OpaquePredicate();
        var query = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .WhereTraversalNodes(node => opaque.Allows(node.Key))
            .ReachabilityBetween(1, 4);

        using var observation = database.Probe.Observe();

        // Act
        var support = query.InspectSupport();

        // Assert
        Assert.Equal(GraphSupportStatus.Conditional, support.Status);
        Assert.Contains(support.Requirements, requirement => requirement.Code == "NativeQueryTranslationRequired");
        Assert.Equal(0, opaque.Calls);
        Assert.Empty(database.Probe.Commands);
        Assert.Equal(
            ConnectionState.Closed,
            context.Database.GetDbConnection()
                .State);

        Assert.Empty(context.ChangeTracker.Entries());
    }
}
