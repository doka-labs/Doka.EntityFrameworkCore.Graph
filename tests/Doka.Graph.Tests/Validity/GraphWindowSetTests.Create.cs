namespace Doka.Graph.Tests;

public sealed partial class GraphWindowSetTests
{
    [Fact]
    public void Create_EmptyInput_HasNoAvailableInstant()
    {
        // Arrange
        var instant = s_originUtc;

        // Act
        var result = GraphWindowSet.Create([]);

        // Assert
        Assert.Same(GraphWindowSet.Empty, result);
        Assert.Empty(result.Windows.ToArray());
        Assert.False(result.Contains(instant));
    }

    [Fact]
    public void Create_OverlappingAndTouchingInputs_BecomeOneMaximalWindow()
    {
        // Arrange
        GraphTimeWindow[] input = [Window(4, 8), Window(0, 3), Window(2, 4), Window(0, 3)];

        // Act
        var result = GraphWindowSet.Create(input);

        // Assert
        Assert.Equal(1, result.Count);
        Assert.Equal(Window(0, 8), result[0]);
    }

    [Fact]
    public void Create_PositiveGap_RemainsUnavailable()
    {
        // Arrange
        GraphTimeWindow[] input = [Window(4, 6), Window(0, 3)];

        // Act
        var result = GraphWindowSet.Create(input);

        // Assert
        Assert.Equal(2, result.Count);
        Assert.Equal(Window(0, 3), result[0]);
        Assert.Equal(Window(4, 6), result[1]);
        Assert.False(result.Contains(At(3)));
    }

    [Theory]
    [MemberData(nameof(RawWindowPairs))]
    public void Create_Canonicalization_PreservesIndependentRawWindowMembership(
        int firstIndex,
        int secondIndex
    )
    {
        // Arrange
        GraphTimeWindow[] input = [s_inputWindows[firstIndex], s_inputWindows[secondIndex]];
        var expected = RawMembership(input);

        // Act
        var result = GraphWindowSet.Create(input);
        var actual = ObserveMembership(result);

        // Assert
        Assert.Equal(expected, actual);
        AssertCanonical(result);
    }

    [Fact]
    public void Create_UnboundedSides_CanMeetAtOneInstant()
    {
        // Arrange
        GraphTimeWindow[] input = [new(null, At(0)), new(At(0), null)];

        // Act
        var result = GraphWindowSet.Create(input);

        // Assert
        Assert.Same(GraphWindowSet.Unbounded, result);
    }

    [Fact]
    public void Create_LowerInfinityBeforeMinimum_IsNotReplacedWithAMinimumSentinel()
    {
        // Arrange
        var minimum = DateTime.SpecifyKind(DateTime.MinValue, DateTimeKind.Utc);
        var window = new GraphTimeWindow(null, minimum);

        // Act
        var set = GraphWindowSet.Create([window]);

        // Assert
        Assert.Equal(1, set.Count);
        Assert.Equal(window, set[0]);
        Assert.False(set.Contains(minimum));
    }

    [Fact]
    public void Create_CallerBufferMutation_CannotChangeTheOwnedSet()
    {
        // Arrange
        GraphTimeWindow[] input = [Window(0, 3), Window(5, 8)];
        var expected = (GraphTimeWindow[])input.Clone();

        // Act
        var set = GraphWindowSet.Create(input);
        Array.Fill(input, new GraphTimeWindow(null, null));

        // Assert
        Assert.Equal(expected, set.Windows.ToArray());
        Assert.False(set.Contains(At(4)));
    }

    [Fact]
    public void Create_LargeRedundantInput_RetainsOnlyItsCanonicalWindow()
    {
        // Arrange
        var input = new GraphTimeWindow[2048];
        Array.Fill(input, Window(0, 8));

        // Act
        var set = GraphWindowSet.Create(input);

        // Assert
        Assert.Equal(1, set.Count);
        Assert.Equal(1, set.Windows.Length);
        Assert.Equal(Window(0, 8), set[0]);
    }

    [Fact]
    public void Create_AValidNeighbor_CannotRepairAnEmptyRawWindow()
    {
        // Arrange
        GraphTimeWindow[] input = [Window(0, 100), Window(3, 3)];

        // Act
        var error = Record.Exception(() => GraphWindowSet.Create(input));

        // Assert
        Assert.Equal(
            GraphTimeFailureReason.EmptyWindow,
            Assert.IsType<GraphTimeException>(error)
                .Reason);
    }

    [Fact]
    public void Create_AValidNeighbor_CannotRepairAPrecisionCollapsedWindow()
    {
        // Arrange
        GraphTimeWindow[] input = [Window(0, 100), Window(2, 8)];

        // Act
        var error = Record.Exception(() => GraphWindowSet.Create(input, GraphTimePolicy.Microseconds));

        // Assert
        Assert.Equal(
            GraphTimeFailureReason.CollapsedWindow,
            Assert.IsType<GraphTimeException>(error)
                .Reason);
    }
}
