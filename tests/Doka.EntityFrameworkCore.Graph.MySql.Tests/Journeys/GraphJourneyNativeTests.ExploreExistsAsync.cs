namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphJourneyNativeTests
{
    /// <summary>Completes one independently selected exploration terminal on a positive fixture.</summary>
    /// <param name="target">The selected native server.</param>
    /// <param name="scenario">The independent temporal fixture.</param>
    /// <param name="objective">The independently selected public terminal objective.</param>
    [Theory]
    [MemberData(nameof(ExplorationTerminalCases))]
    public async Task ExploreExistsAsync_PublicJourneyExplorationTerminals_CompleteTheirPositiveFixture(
        string target,
        string scenario,
        GraphJourneyObjective objective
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
        var result = objective switch
        {
            GraphJourneyObjective.Existence => await query.ExploreExistsAsync(cancellationToken),
            GraphJourneyObjective.Any => await query.ExploreFindAsync(cancellationToken),
            GraphJourneyObjective.EarliestArrival => await query.ExploreEarliestArrivalAsync(cancellationToken),
            GraphJourneyObjective.Fastest => await query.ExploreFastestAsync(cancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(objective)),
        };

        // Assert
        Assert.True(result.IsComplete);
        Assert.NotNull(result.Result);
        Assert.True(result.Result.Exists);
        AssertJourneyReadReleased(database, context, transaction);
    }
}
