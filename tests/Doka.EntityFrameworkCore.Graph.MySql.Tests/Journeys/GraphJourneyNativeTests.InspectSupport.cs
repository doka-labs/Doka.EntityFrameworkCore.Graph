namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphJourneyNativeTests
{
    /// <summary>Inspects each declared journey fixture without dispatching native work.</summary>
    /// <param name="target">The selected native server.</param>
    /// <param name="scenario">The independent temporal fixture.</param>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task InspectSupport_PublicJourney_SupportInspectionDoesNotDispatchNativeCommands(
        string target,
        string scenario
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, scenario),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, scenario, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var query = CreateJourneyQuery(context, scenario);
        using var observation = database.Probe.Observe();

        // Act
        var support = query.InspectSupport(GraphJourneyObjective.EarliestArrival);

        // Assert
        Assert.Equal(GraphSupportStatus.Conditional, support.Status);
        Assert.Empty(database.Probe.Commands);
        AssertJourneyReadReleased(database, context, transaction);
    }
}
