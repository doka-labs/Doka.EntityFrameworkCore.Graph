namespace Doka.Graph.Tests;

public sealed partial class GraphWindowSetTests
{
    [Theory]
    [InlineData(-3, false)]
    [InlineData(0, true)]
    [InlineData(2, true)]
    [InlineData(3, false)]
    public void Contains_Membership_UsesAnInclusiveStartAndExclusiveEnd(
        int tick,
        bool expected
    )
    {
        // Arrange
        var set = GraphWindowSet.Create([Window(0, 3)]);

        // Act
        var actual = set.Contains(At(tick));

        // Assert
        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData(DateTimeKind.Local)]
    [InlineData(DateTimeKind.Unspecified)]
    public void Contains_Membership_DoesNotReinterpretAnUnconvertedInput(
        DateTimeKind kind
    )
    {
        // Arrange
        var input = new DateTime(s_originUtc.Ticks, kind);

        // Act
        var error = Record.Exception(() => GraphWindowSet.Unbounded.Contains(input));

        // Assert
        var typed = Assert.IsType<ArgumentException>(error);
        Assert.Equal("utc", typed.ParamName);
    }

    [Fact]
    public void Contains_UpperInfinity_IncludesTheLargestRepresentableInstant()
    {
        // Arrange
        var maximum = DateTime.SpecifyKind(DateTime.MaxValue, DateTimeKind.Utc);
        var set = GraphWindowSet.Create([new GraphTimeWindow(At(0), null)]);

        // Act
        var actual = set.Contains(maximum);

        // Assert
        Assert.True(actual);
    }

    [Fact]
    public void Contains_AFiniteMaximum_EndStillExcludesThatInstant()
    {
        // Arrange
        var maximum = DateTime.SpecifyKind(DateTime.MaxValue, DateTimeKind.Utc);
        var set = GraphWindowSet.Create([new GraphTimeWindow(null, maximum)]);

        // Act
        var actual = set.Contains(maximum);

        // Assert
        Assert.False(actual);
    }

    [Fact]
    public void Contains_StoredMicroseconds_DoNotRoundMembershipInstants()
    {
        // Arrange
        var set = GraphWindowSet.Create([Window(1, 21)], GraphTimePolicy.Microseconds);

        // Act
        var available = set.Contains(At(19));
        var expired = set.Contains(At(20));

        // Assert
        Assert.Equal(Window(0, 20), set[0]);
        Assert.True(available);
        Assert.False(expired);
    }
}
