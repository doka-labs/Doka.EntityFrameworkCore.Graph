namespace Doka.Graph.Tests;

public sealed partial class GraphWindowSetTests
{
    [Theory]
    [MemberData(nameof(MaskPairs))]
    public void Except_Withdrawal_MatchesIndependentBooleanDifference(
        int firstMask,
        int secondMask
    )
    {
        // Arrange
        var first = FromMask(firstMask);
        var second = FromMask(secondMask);
        var expected = MaskMembership(firstMask & ~secondMask);

        // Act
        var result = first.Except(second);
        var actual = ObserveMembership(result);

        // Assert
        Assert.Equal(expected, actual);
        AssertCanonical(result);
    }

    [Theory]
    [MemberData(nameof(RawWindowPairs))]
    public void Except_WithdrawalWithInfiniteBounds_MatchesRawPredicates(
        int firstIndex,
        int secondIndex
    )
    {
        // Arrange
        var firstWindow = s_inputWindows[firstIndex];
        var secondWindow = s_inputWindows[secondIndex];
        var first = GraphWindowSet.Create([firstWindow]);
        var second = GraphWindowSet.Create([secondWindow]);
        var expected = RawBinaryMembership(firstWindow, secondWindow, 2);

        // Act
        var result = first.Except(second);
        var actual = ObserveMembership(result);

        // Assert
        Assert.Equal(expected, actual);
        AssertCanonical(result);
    }

    [Fact]
    public void Except_WithdrawingMiddleCoverage_SplitsTheWindow()
    {
        // Arrange
        var original = GraphWindowSet.Create([Window(0, 10)]);
        var withdrawal = GraphWindowSet.Create([Window(3, 7)]);

        // Act
        var result = original.Except(withdrawal);

        // Assert
        Assert.Equal(new[] { Window(0, 3), Window(7, 10) }, result.Windows.ToArray());
        Assert.Equal(Window(0, 10), original[0]);
    }

    [Fact]
    public void Except_OneWithdrawal_MaySpanSeveralOriginalWindows()
    {
        // Arrange
        var original = GraphWindowSet.Create([Window(0, 2), Window(4, 6), Window(8, 10)]);
        var withdrawal = GraphWindowSet.Create([Window(1, 9)]);

        // Act
        var result = original.Except(withdrawal);

        // Assert
        Assert.Equal(new[] { Window(0, 1), Window(9, 10) }, result.Windows.ToArray());
    }

    [Fact]
    public void Except_MultipleWithdrawals_PreserveBothInfiniteSidesAcrossAnOriginalGap()
    {
        // Arrange
        var original = GraphWindowSet.Create([new GraphTimeWindow(null, At(2)), new GraphTimeWindow(At(4), null)]);
        var withdrawal = GraphWindowSet.Create([Window(1, 5), Window(7, 9)]);
        GraphTimeWindow[] expected = [new(null, At(1)), Window(5, 7), new(At(9), null)];

        // Act
        var result = original.Except(withdrawal);

        // Assert
        Assert.Equal(expected, result.Windows.ToArray());
        AssertCanonical(result);
    }

    [Fact]
    public void Except_RemovingTheWholeTimeSet_ProducesEmptyAvailability()
    {
        // Arrange
        var original = GraphWindowSet.Create([Window(0, 2), Window(4, 6)]);

        // Act
        var result = original.Except(GraphWindowSet.Unbounded);

        // Assert
        Assert.Same(GraphWindowSet.Empty, result);
        Assert.Equal(2, original.Count);
    }

    [Fact]
    public void Except_WithdrawingItself_ProducesEmptyAvailability()
    {
        // Arrange
        var original = GraphWindowSet.Create([Window(0, 2), Window(4, 6)]);

        // Act
        var result = original.Except(original);

        // Assert
        Assert.Same(GraphWindowSet.Empty, result);
    }

    [Fact]
    public void Except_ExactWithdrawal_DoesNotRemoveBoundaryNeighbors()
    {
        // Arrange
        var first = GraphWindowSet.Create([Window(0, 3), Window(7, 10)]);
        var second = GraphWindowSet.Create([Window(3, 7)]);

        // Act
        var result = first.Except(second);

        // Assert
        Assert.Equal(first.Windows.ToArray(), result.Windows.ToArray());
    }

    [Fact]
    public void Except_WithdrawingFiniteWindowFromUnbounded_KeepsBothInfiniteSides()
    {
        // Arrange
        var withdrawal = GraphWindowSet.Create([Window(0, 3)]);

        // Act
        var result = GraphWindowSet.Unbounded.Except(withdrawal);

        // Assert
        Assert.Equal(
            new[] { new GraphTimeWindow(null, At(0)), new GraphTimeWindow(At(3), null) },
            result.Windows.ToArray());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Except_WithdrawingAnInfiniteSide_KeepsTheOppositeSide(
        bool lower
    )
    {
        // Arrange
        var removed = lower
            ? new GraphTimeWindow(null, At(0))
            : new GraphTimeWindow(At(0), null);

        var expected = lower
            ? new GraphTimeWindow(At(0), null)
            : new GraphTimeWindow(null, At(0));

        var withdrawal = GraphWindowSet.Create([removed]);

        // Act
        var result = GraphWindowSet.Unbounded.Except(withdrawal);

        // Assert
        Assert.Equal(1, result.Count);
        Assert.Equal(expected, result[0]);
    }

    [Fact]
    public void Except_RemovingAllRepresentableInstants_KeepsTheFormalLowerInfiniteWindow()
    {
        // Arrange
        var minimum = DateTime.SpecifyKind(DateTime.MinValue, DateTimeKind.Utc);
        var removed = GraphWindowSet.Create([new GraphTimeWindow(minimum, null)]);

        // Act
        var result = GraphWindowSet.Unbounded.Except(removed);

        // Assert
        Assert.Equal(1, result.Count);
        Assert.Equal(new GraphTimeWindow(null, minimum), result[0]);
    }

    [Fact]
    public void Except_RemovingFiniteMaximumCoverage_KeepsTheMaximumInstant()
    {
        // Arrange
        var maximum = DateTime.SpecifyKind(DateTime.MaxValue, DateTimeKind.Utc);
        var removed = GraphWindowSet.Create([new GraphTimeWindow(null, maximum)]);

        // Act
        var result = GraphWindowSet.Unbounded.Except(removed);

        // Assert
        Assert.Equal(1, result.Count);
        Assert.Equal(new GraphTimeWindow(maximum, null), result[0]);
        Assert.True(result.Contains(maximum));
    }
}
