namespace Doka.Graph.Tests;

public sealed partial class GraphWindowSetTests
{
    [Theory]
    [MemberData(nameof(MaskPairs))]
    public void Union_Union_MatchesIndependentBooleanUnion(
        int firstMask,
        int secondMask
    )
    {
        // Arrange
        var first = FromMask(firstMask);
        var second = FromMask(secondMask);
        var expected = MaskMembership(firstMask | secondMask);

        // Act
        var result = first.Union(second);
        var actual = ObserveMembership(result);

        // Assert
        Assert.Equal(expected, actual);
        AssertCanonical(result);
    }

    [Theory]
    [MemberData(nameof(RawWindowPairs))]
    public void Union_UnionWithInfiniteBounds_MatchesRawPredicates(
        int firstIndex,
        int secondIndex
    )
    {
        // Arrange
        var firstWindow = s_inputWindows[firstIndex];
        var secondWindow = s_inputWindows[secondIndex];
        var first = GraphWindowSet.Create([firstWindow]);
        var second = GraphWindowSet.Create([secondWindow]);
        var expected = RawBinaryMembership(firstWindow, secondWindow, 0);

        // Act
        var result = first.Union(second);
        var actual = ObserveMembership(result);

        // Assert
        Assert.Equal(expected, actual);
        AssertCanonical(result);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void Union_BinaryOperations_PreserveBothInputSetsAndTheirMembership(
        int operation
    )
    {
        // Arrange
        var first = GraphWindowSet.Create([new GraphTimeWindow(null, At(2)), Window(4, 8)]);
        var second = GraphWindowSet.Create([Window(-1, 5), new GraphTimeWindow(At(7), null)]);
        var firstWindows = first.Windows.ToArray();
        var secondWindows = second.Windows.ToArray();
        var firstMembership = ObserveMembership(first);
        var secondMembership = ObserveMembership(second);

        // Act
        var result = operation switch
        {
            0 => first.Union(second),
            1 => first.Intersect(second),
            _ => first.Except(second),
        };

        // Assert
        Assert.NotNull(result);
        Assert.Equal(firstWindows, first.Windows.ToArray());
        Assert.Equal(secondWindows, second.Windows.ToArray());
        Assert.Equal(firstMembership, ObserveMembership(first));
        Assert.Equal(secondMembership, ObserveMembership(second));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void Union_NullSetOperand_IsRejected(
        int operation
    )
    {
        // Arrange
        var set = GraphWindowSet.Create([Window(0, 3)]);

        // Act
        // WHY: Deliberately violate nullable annotations to verify the public runtime boundary.
        var error = Record.Exception(() => operation switch
        {
            0 => set.Union(null!),
            1 => set.Intersect(null!),
            _ => set.Except(null!),
        });

        // Assert
        var typed = Assert.IsType<ArgumentNullException>(error);
        Assert.Equal("other", typed.ParamName);
    }
}
