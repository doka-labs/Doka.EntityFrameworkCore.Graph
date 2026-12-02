namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphJourneyNativeTests
{
    /// <summary>Proves positive temporal existence independently of witness and optimum terminals.</summary>
    /// <param name="target">The selected native server.</param>
    /// <param name="scenario">The independent temporal fixture.</param>
    [Theory]
    [MemberData(nameof(SuccessfulJourneyCases))]
    public async Task ExistsAsync_PublicJourneyExistence_PreservesItsPositiveFixture(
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
        var exists = await query.ExistsAsync(cancellationToken);

        // Assert
        Assert.True(exists);
        AssertJourneyReadReleased(database, context, transaction);
    }

    /// <summary>Checks one independently chosen waiting, departure, or availability boundary.</summary>
    /// <param name="target">The selected native server.</param>
    /// <param name="scenario">The independent temporal fixture.</param>
    /// <param name="variant">The independently selected boundary condition.</param>
    /// <param name="expected">The literal expected existence proof.</param>
    [Theory]
    [MemberData(nameof(JourneyBoundaryCases))]
    public async Task ExistsAsync_PublicJourneyBoundaries_KeepTheirIndependentInclusiveMeaning(
        string target,
        string scenario,
        string variant,
        bool expected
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

        var query = JourneyBoundaryQuery(context, scenario, variant);
        using var observation = database.Probe.Observe();

        // Act
        var exists = await query.ExistsAsync(cancellationToken);

        // Assert
        Assert.Equal(expected, exists);
        AssertJourneyReadReleased(database, context, transaction);
    }
}
