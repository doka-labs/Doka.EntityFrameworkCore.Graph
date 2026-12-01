namespace Doka.Graph.Tests;

public sealed partial class ExactCostTests
{
    [Theory]
    [MemberData(nameof(IntegerValues))]
    public void ToInt64_NativeIntegerValue_RoundTripsExactly(
        long input,
        bool compact
    )
    {
        // Arrange
        var expected = input;

        // Act
        var result = compact
            ? CompactInteger
                .From(input)
                .ToInt64()
            : ExactInteger
                .From(input)
                .ToInt64();

        // Assert
        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ToInt64_IntegerIntermediateAboveLongMaximum_CanCompensateExactly(
        bool compact
    )
    {
        // Arrange
        const long maximum = long.MaxValue;

        // Act
        var result = compact
            ? CompactInteger
                .From(maximum)
                .Add(CompactInteger.From(maximum))
                .Subtract(CompactInteger.From(maximum))
                .ToInt64()
            : ExactInteger
                .From(maximum)
                .Add(ExactInteger.From(maximum))
                .Subtract(ExactInteger.From(maximum))
                .ToInt64();

        // Assert
        Assert.Equal(long.MaxValue, result);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ToInt64_IntegerIntermediateBelowLongMinimum_CanCompensateExactly(
        bool compact
    )
    {
        // Arrange
        const long minimum = long.MinValue;

        // Act
        var result = compact
            ? CompactInteger
                .From(minimum)
                .Add(CompactInteger.From(minimum))
                .Subtract(CompactInteger.From(minimum))
                .ToInt64()
            : ExactInteger
                .From(minimum)
                .Add(ExactInteger.From(minimum))
                .Subtract(ExactInteger.From(minimum))
                .ToInt64();

        // Assert
        Assert.Equal(long.MinValue, result);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void ToInt64_NonrepresentableIntegerResult_HasADistinctClassifiedFailure(
        bool compact,
        bool negative
    )
    {
        // Arrange
        var input = negative
            ? long.MinValue
            : long.MaxValue;

        var increment = negative
            ? -1
            : 1;

        // Act
        var error = Record.Exception(() => compact
            ? CompactInteger
                .From(input)
                .Add(CompactInteger.From(increment))
                .ToInt64()
            : ExactInteger
                .From(input)
                .Add(ExactInteger.From(increment))
                .ToInt64());

        // Assert
        var range = Assert.IsType<GraphCostRangeException>(error);
        Assert.Equal(GraphErrorCode.ResultNotRepresentable, range.Code);
    }

    [Fact]
    public void ToInt64_ExpandedPrefix_CanCompensateToTheNativeResultWithoutDemotion()
    {
        // Arrange
        var prefix = new CompactInteger(Int128.MaxValue).Add(CompactInteger.From(1));
        var removal = new CompactInteger(Int128.MaxValue);

        // Act
        var result = prefix
            .Subtract(removal)
            .ToInt64();

        // Assert
        Assert.Equal(1, result);
    }
}
