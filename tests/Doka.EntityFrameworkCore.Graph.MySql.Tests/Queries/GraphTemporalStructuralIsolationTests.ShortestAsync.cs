namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphTemporalStructuralIsolationTests
{
    /// <summary>Answers the shortest path structurally without adding a calendar source or its configuration duties
    /// (GAP-008, CW-014).</summary>
    /// <param name="target">The selected native server profile.</param>
    [Theory]
    [MemberData(nameof(Targets))]
    [Trait("CalendarAcceptance", "GAP-008")]
    [Trait("CalendarAcceptance", "CW-014")]
    public async Task ShortestAsync_StructuralViewWithoutCalendarSource_IgnoresTemporalRows(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var activation = new ActivationObservation();
        await using var resources = new GraphTestResources();
        var arranged = await ArrangeCaseAsync(resources, target, false, cancellationToken);
        using var observation = arranged.Database.Probe.Observe();
        var support = InspectSupport(arranged);

        // Act
        var path = await arranged
            .Scope
            .PathsBetween(1, 3)
            .ShortestAsync(cancellationToken);

        var absentPath = await arranged
            .Scope
            .PathsBetween(3, 1)
            .ShortestAsync(cancellationToken);

        // Assert
        var result = Assert.IsType<GraphPathResult<long, long, long>>(path);
        var missing = Assert.IsType<GraphPathResult<long, long, long>>(absentPath);

        Assert.Equal(GraphPathOutcome.Found, result.Outcome);
        var witness = Assert.IsType<GraphPath<long, long, long>>(result.Path);

        Assert.Equal(2, witness.Count);
        Assert.Equal(new long[] { 1, 2 }, witness.Select(step => step.From.Key));
        Assert.Equal(new long[] { 2, 3 }, witness.Select(step => step.To.Key));
        Assert.Equal(new long[] { 101, 102 }, witness.Select(step => step.Edge.Key));
        Assert.Equal(GraphPathOutcome.NoRoute, missing.Outcome);
        Assert.Null(missing.Path);
        AssertIsolated(arranged, support, activation);
    }

    /// <summary>Answers the shortest path structurally with actual calendar roles (GW-013, CF-010, CP-013, MD-011,
    /// RC-018, RB-020).</summary>
    /// <param name="target">The selected native server profile.</param>
    [Theory]
    [MemberData(nameof(Targets))]
    [Trait("CalendarAcceptance", "GW-013")]
    [Trait("CalendarAcceptance", "CF-010")]
    [Trait("CalendarAcceptance", "CP-013")]
    [Trait("CalendarAcceptance", "MD-011")]
    [Trait("CalendarAcceptance", "RC-018")]
    [Trait("CalendarAcceptance", "RB-020")]
    public async Task ShortestAsync_StructuralViewWithCalendarRoles_LeavesUnusableCalendarProfilesAndExceptionsUnread(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var activation = new ActivationObservation();
        await using var resources = new GraphTestResources();
        var arranged = await ArrangeCaseAsync(resources, target, true, cancellationToken);
        using var observation = arranged.Database.Probe.Observe();
        var support = InspectSupport(arranged);

        // Act
        var path = await arranged
            .Scope
            .PathsBetween(1, 3)
            .ShortestAsync(cancellationToken);

        var absentPath = await arranged
            .Scope
            .PathsBetween(3, 1)
            .ShortestAsync(cancellationToken);

        // Assert
        var result = Assert.IsType<GraphPathResult<long, long, long>>(path);
        var missing = Assert.IsType<GraphPathResult<long, long, long>>(absentPath);

        Assert.Equal(GraphPathOutcome.Found, result.Outcome);
        var witness = Assert.IsType<GraphPath<long, long, long>>(result.Path);

        Assert.Equal(2, witness.Count);
        Assert.Equal(new long[] { 1, 2 }, witness.Select(step => step.From.Key));
        Assert.Equal(new long[] { 2, 3 }, witness.Select(step => step.To.Key));
        Assert.Equal(new long[] { 101, 102 }, witness.Select(step => step.Edge.Key));
        Assert.Equal(GraphPathOutcome.NoRoute, missing.Outcome);
        Assert.Null(missing.Path);
        AssertIsolated(arranged, support, activation);
    }
}
