namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphTemporalStructuralIsolationTests
{
    /// <summary>Answers reachability structurally without adding a calendar source or its configuration duties
    /// (GAP-008, CW-014).</summary>
    /// <param name="target">The selected native server profile.</param>
    [Theory]
    [MemberData(nameof(Targets))]
    [Trait("CalendarAcceptance", "GAP-008")]
    [Trait("CalendarAcceptance", "CW-014")]
    public async Task ExecuteAsync_StructuralViewWithoutCalendarSource_IgnoresTemporalRows(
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
        var positive = await arranged
            .Scope
            .ReachabilityBetween(1, 3)
            .ExecuteAsync(cancellationToken);

        var negative = await arranged
            .Scope
            .ReachabilityBetween(3, 1)
            .ExecuteAsync(cancellationToken);

        // Assert
        Assert.True(positive);
        Assert.False(negative);
        AssertIsolated(arranged, support, activation);
    }

    /// <summary>Answers reachability structurally with actual calendar roles (GW-013, CF-010, CP-013, MD-011, RC-018,
    /// RB-020).</summary>
    /// <param name="target">The selected native server profile.</param>
    [Theory]
    [MemberData(nameof(Targets))]
    [Trait("CalendarAcceptance", "GW-013")]
    [Trait("CalendarAcceptance", "CF-010")]
    [Trait("CalendarAcceptance", "CP-013")]
    [Trait("CalendarAcceptance", "MD-011")]
    [Trait("CalendarAcceptance", "RC-018")]
    [Trait("CalendarAcceptance", "RB-020")]
    public async Task ExecuteAsync_StructuralViewWithCalendarRoles_LeavesUnusableCalendarProfilesAndExceptionsUnread(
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
        var positive = await arranged
            .Scope
            .ReachabilityBetween(1, 3)
            .ExecuteAsync(cancellationToken);

        var negative = await arranged
            .Scope
            .ReachabilityBetween(3, 1)
            .ExecuteAsync(cancellationToken);

        // Assert
        Assert.True(positive);
        Assert.False(negative);
        AssertIsolated(arranged, support, activation);
    }
}
