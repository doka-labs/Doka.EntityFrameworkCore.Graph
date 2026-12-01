namespace Doka.Graph.Tests;

public sealed partial class ExactCostTests
{
    [Theory]
    [MemberData(nameof(DecimalValues))]
    public void ToDecimal_NativeDecimalValue_RoundTripsExactly(
        decimal input,
        bool compact
    )
    {
        // Arrange
        var expected = input;

        // Act
        var result = compact
            ? CompactDecimal
                .From(input)
                .ToDecimal()
            : ExactDecimal
                .From(input)
                .ToDecimal();

        // Assert
        Assert.Equal(expected, result);
    }

    [Theory]
    [MemberData(nameof(DecimalSums))]
    public void ToDecimal_DecimalAddition_MatchesLiteralExpectation(
        decimal left,
        decimal right,
        decimal expected,
        bool compact
    )
    {
        // Arrange
        var first = left;
        var second = right;

        // Act
        var result = compact
            ? CompactDecimal
                .From(first)
                .Add(CompactDecimal.From(second))
                .ToDecimal()
            : ExactDecimal
                .From(first)
                .Add(ExactDecimal.From(second))
                .ToDecimal();

        // Assert
        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ToDecimal_DecimalWideAlignment_KeepsTheSmallTermForLaterCompensation(
        bool compact
    )
    {
        // Arrange
        const decimal large = 10000000000000000000000000000m;
        const decimal tiny = 0.0000000000000000000000000001m;

        // Act
        var result = compact
            ? CompactDecimal
                .From(large)
                .Add(CompactDecimal.From(tiny))
                .Subtract(CompactDecimal.From(large))
                .ToDecimal()
            : ExactDecimal
                .From(large)
                .Add(ExactDecimal.From(tiny))
                .Subtract(ExactDecimal.From(large))
                .ToDecimal();

        // Assert
        Assert.Equal(tiny, result);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ToDecimal_TinyNegativeDifferenceAfterALargePrefix_RemainsNegative(
        bool compact
    )
    {
        // Arrange
        const decimal large = 10000000000000000000000000000m;
        const decimal tiny = 0.0000000000000000000000000001m;

        // Act
        var result = compact
            ? CompactDecimal
                .From(large)
                .Subtract(CompactDecimal.From(tiny))
                .Subtract(CompactDecimal.From(large))
                .ToDecimal()
            : ExactDecimal
                .From(large)
                .Subtract(ExactDecimal.From(tiny))
                .Subtract(ExactDecimal.From(large))
                .ToDecimal();

        // Assert
        Assert.Equal(-tiny, result);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ToDecimal_ExactDecimalResult_DoesNotRoundAwayAnUnrepresentableFraction(
        bool compact
    )
    {
        // Arrange
        const decimal large = 10000000000000000000000000000m;
        const decimal tiny = 0.0000000000000000000000000001m;

        // Act
        var error = Record.Exception(() => compact
            ? CompactDecimal
                .From(large)
                .Add(CompactDecimal.From(tiny))
                .ToDecimal()
            : ExactDecimal
                .From(large)
                .Add(ExactDecimal.From(tiny))
                .ToDecimal());

        // Assert
        var range = Assert.IsType<GraphCostRangeException>(error);
        Assert.Equal(GraphErrorCode.ResultNotRepresentable, range.Code);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ToDecimal_ExactProjection_RejectsANonzeroRemainderAfterRemovingOneTrailingZero(
        bool compact
    )
    {
        // Arrange
        const decimal maximum = decimal.MaxValue;
        const decimal fraction = 0.10m;

        // Act
        var error = Record.Exception(() => compact
            ? CompactDecimal
                .From(maximum)
                .Add(CompactDecimal.From(fraction))
                .ToDecimal()
            : ExactDecimal
                .From(maximum)
                .Add(ExactDecimal.From(fraction))
                .ToDecimal());

        // Assert
        var range = Assert.IsType<GraphCostRangeException>(error);
        Assert.Equal(GraphErrorCode.ResultNotRepresentable, range.Code);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void ToDecimal_DecimalResultBeyondItsMagnitudeRange_IsRejectedExactly(
        bool compact,
        bool negative
    )
    {
        // Arrange
        var value = negative
            ? decimal.MinValue
            : decimal.MaxValue;

        var increment = negative
            ? -1m
            : 1m;

        // Act
        var error = Record.Exception(() => compact
            ? CompactDecimal
                .From(value)
                .Add(CompactDecimal.From(increment))
                .ToDecimal()
            : ExactDecimal
                .From(value)
                .Add(ExactDecimal.From(increment))
                .ToDecimal());

        // Assert
        Assert.IsType<GraphCostRangeException>(error);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ToDecimal_ExactTrailingZeroReduction_CanRecoverARepresentableDecimal(
        bool compact
    )
    {
        // Arrange
        var coefficient = ((BigInteger.One << 96) - BigInteger.One) * 10;

        // Act
        var result = compact
            ? new CompactDecimal(CompactInteger.FromBigInteger(coefficient), 1).ToDecimal()
            : new ExactDecimal(coefficient, 1).ToDecimal();

        // Assert
        Assert.Equal(decimal.MaxValue, result);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ToDecimal_TrailingZeroReduction_PreservesNegativeSign(
        bool compact
    )
    {
        // Arrange
        var coefficient = -((BigInteger.One << 96) - BigInteger.One) * 10;

        // Act
        var result = compact
            ? new CompactDecimal(CompactInteger.FromBigInteger(coefficient), 1).ToDecimal()
            : new ExactDecimal(coefficient, 1).ToDecimal();

        // Assert
        Assert.Equal(decimal.MinValue, result);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ToDecimal_ReducingAll28TrailingZeros_KeepsTheExactLargeValue(
        bool compact
    )
    {
        // Arrange
        var coefficient = BigInteger.Pow(10, 56);

        // Act
        var result = compact
            ? new CompactDecimal(CompactInteger.FromBigInteger(coefficient), 28).ToDecimal()
            : new ExactDecimal(coefficient, 28).ToDecimal();

        // Assert
        Assert.Equal(10000000000000000000000000000m, result);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ToDecimal_DecimalNegation_PreservesAllCoefficientBitsAndScale(
        bool compact
    )
    {
        // Arrange
        const decimal input = 12345678901234567890.123456789m;

        // Act
        var result = compact
            ? CompactDecimal
                .From(input)
                .Negate()
                .ToDecimal()
            : ExactDecimal
                .From(input)
                .Negate()
                .ToDecimal();

        // Assert
        Assert.Equal(-12345678901234567890.123456789m, result);
    }
}
