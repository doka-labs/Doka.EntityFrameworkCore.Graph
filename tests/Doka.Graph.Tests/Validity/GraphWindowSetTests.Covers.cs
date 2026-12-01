namespace Doka.Graph.Tests;

public sealed partial class GraphWindowSetTests
{
    [Theory]
    [MemberData(nameof(CoverageCases))]
    public void Covers_ContinuousCoverage_MatchesIndependentTickEnumeration(
        int mask,
        int departure,
        int arrival
    )
    {
        // Arrange
        var set = FromMask(mask);
        var expected = ExpectedCoverage(mask, departure, arrival);

        // Act
        var actual = set.Covers(At(departure), At(arrival));

        // Assert
        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData(0, 3, true)]
    [InlineData(0, 4, false)]
    [InlineData(2, 2, true)]
    [InlineData(3, 3, false)]
    [InlineData(3, 4, false)]
    public void Covers_Coverage_StillRequiresDepartureWhenDurationIsZero(
        int departure,
        int arrival,
        bool expected
    )
    {
        // Arrange
        var set = GraphWindowSet.Create([Window(0, 3)]);

        // Act
        var actual = set.Covers(At(departure), At(arrival));

        // Assert
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void Covers_TouchingWindows_ProvideContinuousTraversalCoverage()
    {
        // Arrange
        var set = GraphWindowSet.Create([Window(0, 3), Window(3, 6)]);

        // Act
        var actual = set.Covers(At(0), At(6));

        // Assert
        Assert.True(actual);
    }

    [Fact]
    public void Covers_WindowGap_PreventsContinuousTraversalCoverage()
    {
        // Arrange
        var set = GraphWindowSet.Create([Window(0, 3), Window(4, 6)]);

        // Act
        var actual = set.Covers(At(0), At(6));

        // Assert
        Assert.False(actual);
    }

    [Fact]
    public void Covers_ReversedTraversalBounds_AreRejected()
    {
        // Arrange
        var set = GraphWindowSet.Unbounded;

        // Act
        var error = Record.Exception(() => set.Covers(At(2), At(1)));

        // Assert
        var typed = Assert.IsType<ArgumentOutOfRangeException>(error);
        Assert.Equal("arrivalUtc", typed.ParamName);
    }

    [Theory]
    [InlineData(true, DateTimeKind.Local)]
    [InlineData(true, DateTimeKind.Unspecified)]
    [InlineData(false, DateTimeKind.Local)]
    [InlineData(false, DateTimeKind.Unspecified)]
    public void Covers_Coverage_DoesNotReinterpretUnconvertedBounds(
        bool departure,
        DateTimeKind kind
    )
    {
        // Arrange
        var input = new DateTime(s_originUtc.Ticks, kind);
        var first = departure
            ? input
            : s_originUtc;

        var last = departure
            ? s_originUtc
            : input;

        // Act
        var error = Record.Exception(() => GraphWindowSet.Unbounded.Covers(first, last));

        // Assert
        var typed = Assert.IsType<ArgumentException>(error);
        Assert.Equal(
            departure
                ? "departureUtc"
                : "arrivalUtc",
            typed.ParamName);
    }

    [Fact]
    public void Covers_UnboundedTraversal_CanArriveAtTheMaximumInstant()
    {
        // Arrange
        var maximum = DateTime.SpecifyKind(DateTime.MaxValue, DateTimeKind.Utc);

        // Act
        var actual = GraphWindowSet.Unbounded.Covers(maximum, maximum);

        // Assert
        Assert.True(actual);
    }

    [Fact]
    public void Covers_Finite_EndPermitsArrivalAtTheMaximumInstant()
    {
        // Arrange
        var maximum = DateTime.SpecifyKind(DateTime.MaxValue, DateTimeKind.Utc);
        var set = GraphWindowSet.Create([new GraphTimeWindow(At(0), maximum)]);

        // Act
        var actual = set.Covers(At(0), maximum);

        // Assert
        Assert.True(actual);
    }
}
