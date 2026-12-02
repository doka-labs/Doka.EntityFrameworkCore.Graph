namespace Doka.Graph.Tests;

public sealed partial class GraphWindowSetTests
{
    [Theory]
    [MemberData(nameof(MaskPairs))]
    public void Intersect_Intersection_MatchesIndependentBooleanIntersection(
        int firstMask,
        int secondMask
    )
    {
        // Arrange
        var first = FromMask(firstMask);
        var second = FromMask(secondMask);
        var expected = MaskMembership(firstMask & secondMask);

        // Act
        var result = first.Intersect(second);
        var actual = ObserveMembership(result);

        // Assert
        Assert.Equal(expected, actual);
        AssertCanonical(result);
    }

    [Theory]
    [MemberData(nameof(RawWindowPairs))]
    public void Intersect_IntersectionWithInfiniteBounds_MatchesRawPredicates(
        int firstIndex,
        int secondIndex
    )
    {
        // Arrange
        var firstWindow = s_inputWindows[firstIndex];
        var secondWindow = s_inputWindows[secondIndex];
        var first = GraphWindowSet.Create([firstWindow]);
        var second = GraphWindowSet.Create([secondWindow]);
        var expected = RawBinaryMembership(firstWindow, secondWindow, 1);

        // Act
        var result = first.Intersect(second);
        var actual = ObserveMembership(result);

        // Assert
        Assert.Equal(expected, actual);
        AssertCanonical(result);
    }

    [Fact]
    public void Intersect_ContactWithoutOverlap_HasAnEmptyIntersection()
    {
        // Arrange
        var first = GraphWindowSet.Create([Window(0, 3)]);
        var second = GraphWindowSet.Create([Window(3, 7)]);

        // Act
        var result = first.Intersect(second);

        // Assert
        Assert.Same(GraphWindowSet.Empty, result);
    }

    [Fact]
    public void Intersect_Intersection_PreservesTheFormalWindowBeforeMinimum()
    {
        // Arrange
        var minimum = DateTime.SpecifyKind(DateTime.MinValue, DateTimeKind.Utc);
        var original = GraphWindowSet.Create([new GraphTimeWindow(null, minimum)]);
        var other = GraphWindowSet.Create([new GraphTimeWindow(null, At(0))]);

        // Act
        var result = original.Intersect(other);

        // Assert
        Assert.Equal(1, result.Count);
        Assert.Equal(new GraphTimeWindow(null, minimum), result[0]);
    }
}
