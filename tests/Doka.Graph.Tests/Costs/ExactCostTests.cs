namespace Doka.Graph.Tests;

/// <summary>Verifies arithmetic against literal numeric expectations independently of candidate parity.</summary>
public sealed class ExactCostTests
{
    /// <summary>Provides native boundary values independently for each arithmetic representation.</summary>
    public static TheoryData<long, bool> IntegerValues { get; } = CreateIntegerValues();

    /// <summary>Provides exact native decimal values with varied coefficient words, signs and scales.</summary>
    public static TheoryData<decimal, bool> DecimalValues { get; } = CreateDecimalValues();

    /// <summary>Provides literal, exactly representable decimal sums for both implementations.</summary>
    public static TheoryData<decimal, decimal, decimal, bool> DecimalSums { get; } = CreateDecimalSums();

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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Negate_NegatingNativeLongMinimum_PreservesItsExactPositiveMagnitude(
        bool compact
    )
    {
        // Arrange
        const long input = long.MinValue;
        var expected = BigInteger.One << 63;

        // Act
        var value = compact
            ? CompactInteger
                .From(input)
                .Negate()
                .Value
            : ExactInteger
                .From(input)
                .Negate()
                .Value;

        // Assert
        Assert.Equal(expected, value);
    }

    [Theory]
    [InlineData(long.MinValue, long.MaxValue, -1, false)]
    [InlineData(long.MinValue, long.MaxValue, -1, true)]
    [InlineData(long.MaxValue, long.MinValue, 1, false)]
    [InlineData(long.MaxValue, long.MinValue, 1, true)]
    [InlineData(7, 7, 0, false)]
    [InlineData(7, 7, 0, true)]
    public void CompareTo_IntegerOrdering_MatchesTheMathematicalOrder(
        long left,
        long right,
        int expected,
        bool compact
    )
    {
        // Arrange
        var first = left;
        var second = right;

        // Act
        var result = compact
            ? CompactInteger
                .From(first)
                .CompareTo(CompactInteger.From(second))
            : ExactInteger
                .From(first)
                .CompareTo(ExactInteger.From(second));

        // Assert
        Assert.Equal(expected, Math.Sign(result));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Equals_EqualLargeNativeIntegers_HaveNumericEqualityAndCompatibleHashes(
        bool compact
    )
    {
        // Arrange
        const long value = long.MaxValue;

        // Act
        var result = compact
            ? (Equal: CompactInteger
                    .From(value)
                    .Equals(CompactInteger.From(value)),
                LeftHash: CompactInteger
                    .From(value)
                    .GetHashCode(), RightHash: CompactInteger
                    .From(value)
                    .GetHashCode())
            : (Equal: ExactInteger
                    .From(value)
                    .Equals(ExactInteger.From(value)),
                LeftHash: ExactInteger
                    .From(value)
                    .GetHashCode(), RightHash: ExactInteger
                    .From(value)
                    .GetHashCode());

        // Assert
        Assert.True(result.Equal);
        Assert.Equal(result.LeftHash, result.RightHash);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CompareTo_AnUnrepresentableLargerCandidate_RemainsComparableWithoutInvalidatingASmallerResult(
        bool compact
    )
    {
        // Arrange
        const long largePrefix = long.MaxValue;
        const long smaller = 7;

        // Act
        var result = compact
            ? CompactInteger
                .From(smaller)
                .CompareTo(
                    CompactInteger
                        .From(largePrefix)
                        .Add(CompactInteger.From(1)))
            : ExactInteger
                .From(smaller)
                .CompareTo(
                    ExactInteger
                        .From(largePrefix)
                        .Add(ExactInteger.From(1)));

        // Assert
        Assert.True(result < 0);
    }

    [Fact]
    public void Add_CompactPositiveAddition_PromotesBeforeOverflow()
    {
        // Arrange
        var input = new CompactInteger(Int128.MaxValue);
        var one = CompactInteger.From(1);

        // Act
        var result = input.Add(one);

        // Assert
        Assert.True(result.IsExpanded);
        Assert.Equal(BigInteger.One << 127, result.Value);
    }

    [Fact]
    public void Add_CompactNegativeAddition_PromotesBeforeOverflow()
    {
        // Arrange
        var input = new CompactInteger(Int128.MinValue);
        var minusOne = CompactInteger.From(-1);

        // Act
        var result = input.Add(minusOne);

        // Assert
        Assert.True(result.IsExpanded);
        Assert.Equal(-(BigInteger.One << 127) - BigInteger.One, result.Value);
    }

    [Fact]
    public void Subtract_CompactPositiveSubtraction_PromotesBeforeOverflow()
    {
        // Arrange
        var input = new CompactInteger(Int128.MaxValue);
        var minusOne = CompactInteger.From(-1);

        // Act
        var result = input.Subtract(minusOne);

        // Assert
        Assert.True(result.IsExpanded);
        Assert.Equal(BigInteger.One << 127, result.Value);
    }

    [Fact]
    public void Subtract_CompactNegativeSubtraction_PromotesBeforeOverflow()
    {
        // Arrange
        var input = new CompactInteger(Int128.MinValue);
        var one = CompactInteger.From(1);

        // Act
        var result = input.Subtract(one);

        // Assert
        Assert.True(result.IsExpanded);
        Assert.Equal(-(BigInteger.One << 127) - BigInteger.One, result.Value);
    }

    [Fact]
    public void Negate_CompactMinimumNegation_PromotesBeforeOverflow()
    {
        // Arrange
        var input = new CompactInteger(Int128.MinValue);

        // Act
        var result = input.Negate();

        // Assert
        Assert.True(result.IsExpanded);
        Assert.Equal(BigInteger.One << 127, result.Value);
    }

    [Fact]
    public void Subtract_CompactMinimumSubtractingItself_DoesNotNeedAnOverflowingIntermediateNegation()
    {
        // Arrange
        var input = new CompactInteger(Int128.MinValue);

        // Act
        var result = input.Subtract(input);

        // Assert
        Assert.False(result.IsExpanded);
        Assert.Equal(BigInteger.Zero, result.Value);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MultiplyPositive_CompactScaleMultiplication_PromotesTheOriginalCoefficientBeforeOverflow(
        bool negative
    )
    {
        // Arrange
        var coefficient = negative
            ? Int128.MinValue
            : Int128.MaxValue;

        var input = new CompactInteger(coefficient);
        var expected = (BigInteger)coefficient * 10;

        // Act
        var result = input.MultiplyPositive(10);

        // Assert
        Assert.True(result.IsExpanded);
        Assert.Equal(expected, result.Value);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void MultiplyPositive_CompactScaleMultiplication_DistinguishesTheLastFittingAndFirstOverflowingCoefficient(
        bool negative,
        bool firstOverflow
    )
    {
        // Arrange
        var boundary = negative
            ? Int128.MinValue / 10
            : Int128.MaxValue / 10;

        var coefficient = firstOverflow
            ? boundary
            + (negative
                ? -1
                : 1)
            : boundary;

        var input = new CompactInteger(coefficient);
        var expected = (BigInteger)coefficient * 10;

        // Act
        var result = input.MultiplyPositive(10);

        // Assert
        Assert.Equal(firstOverflow, result.IsExpanded);
        Assert.Equal(expected, result.Value);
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

    [Fact]
    public void CompareTo_SmallAndExpandedIntegerRepresentations_HaveNumericEqualityAndCompatibleHashing()
    {
        // Arrange
        var small = CompactInteger.From(42);
        var expanded = CompactInteger.FromBigInteger(new BigInteger(42));

        // Act
        var result = (Order: small.CompareTo(expanded), Equal: small.Equals(expanded),
            SmallHash: small.GetHashCode(), ExpandedHash: expanded.GetHashCode());

        // Assert
        Assert.Equal(0, result.Order);
        Assert.True(result.Equal);
        Assert.Equal(result.SmallHash, result.ExpandedHash);
    }

    [Fact]
    public void CompareTo_ExpandedAndSmallIntegerComparison_PreservesMagnitudeInBothDirections()
    {
        // Arrange
        var large = CompactInteger.FromBigInteger(BigInteger.One << 130);
        var small = CompactInteger.From(long.MaxValue);

        // Act
        var result = (Forward: large.CompareTo(small), Reverse: small.CompareTo(large));

        // Assert
        Assert.True(result.Forward > 0);
        Assert.True(result.Reverse < 0);
    }

    [Fact]
    public void CompareTo_ExpandedNegativeInteger_OrdersBelowNativeMinimumInBothComparisonDirections()
    {
        // Arrange
        var expanded = CompactInteger.FromBigInteger(-(BigInteger.One << 130));
        var native = CompactInteger.From(long.MinValue);

        // Act
        var result = (Forward: expanded.CompareTo(native), Reverse: native.CompareTo(expanded));

        // Assert
        Assert.True(result.Forward < 0);
        Assert.True(result.Reverse > 0);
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

    [Fact]
    public void Add_DecimalAlignment_PromotesToTheLiteral187BitCoefficient()
    {
        // Arrange
        const decimal large = 10000000000000000000000000000m;
        const decimal tiny = 0.0000000000000000000000000001m;
        var expected = BigInteger.Pow(10, 56) + BigInteger.One;

        // Act
        var result = CompactDecimal
            .From(large)
            .Add(CompactDecimal.From(tiny));

        // Assert
        Assert.True(result.Coefficient.IsExpanded);
        Assert.Equal(28, result.Scale);
        Assert.Equal(expected, result.Coefficient.Value);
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
    public void CompareTo_AnUnrepresentableSmallDifference_StillOrdersExactlyBeforeFinalProjection(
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
                .CompareTo(CompactDecimal.From(large))
            : ExactDecimal
                .From(large)
                .Subtract(ExactDecimal.From(tiny))
                .CompareTo(ExactDecimal.From(large));

        // Assert
        Assert.True(result < 0);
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
    public void CompareCompactDecimals_DifferentDecimalScales_HaveNumericEqualityAndCompatibleHashing(
        bool compact
    )
    {
        // Arrange
        const decimal first = 1.0m;
        const decimal second = 1.0000m;

        // Act
        var result = compact
            ? CompareCompactDecimals(CompactDecimal.From(first), CompactDecimal.From(second))
            : CompareExactDecimals(ExactDecimal.From(first), ExactDecimal.From(second));

        // Assert
        Assert.Equal(0, result.Order);
        Assert.True(result.Equal);
        Assert.Equal(result.LeftHash, result.RightHash);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CompareCompactDecimals_BothSignsAndDifferentScalesOfZero_HaveTheSameNumericMeaning(
        bool compact
    )
    {
        // Arrange
        var negativeZero = new decimal(0, 0, 0, true, 28);

        // Act
        var result = compact
            ? CompareCompactDecimals(CompactDecimal.From(negativeZero), default)
            : CompareExactDecimals(ExactDecimal.From(negativeZero), default);

        // Assert
        Assert.Equal(0, result.Order);
        Assert.True(result.Equal);
        Assert.Equal(result.LeftHash, result.RightHash);
    }

    [Fact]
    public void CompareCompactDecimals_SmallAndExpandedDecimalCoefficients_CompareWithTheSameNumericHash()
    {
        // Arrange
        var small = CompactDecimal.From(1.25m);
        var expanded = new CompactDecimal(CompactInteger.FromBigInteger(12500), 4);

        // Act
        var result = CompareCompactDecimals(small, expanded);

        // Assert
        Assert.Equal(0, result.Order);
        Assert.True(result.Equal);
        Assert.Equal(result.LeftHash, result.RightHash);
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CompareTo_SameScaleDecimalOrdering_KeepsTheSignificantSignAndMagnitude(
        bool compact
    )
    {
        // Arrange
        const decimal first = -1.25m;
        const decimal second = 1.25m;

        // Act
        var result = compact
            ? CompactDecimal
                .From(first)
                .CompareTo(CompactDecimal.From(second))
            : ExactDecimal
                .From(first)
                .CompareTo(ExactDecimal.From(second));

        // Assert
        Assert.True(result < 0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Decode_Decoder_ReadsAll96MagnitudeBitsAndTheIndependentSign(
        bool negative
    )
    {
        // Arrange
        var input = new decimal(-1, -1, -1, negative, 28);
        var magnitude = ((Int128)1 << 96) - 1;
        var expected = negative
            ? -magnitude
            : magnitude;

        // Act
        var decoded = DecimalCoefficient.Decode(input);

        // Assert
        Assert.Equal(expected, decoded.Coefficient);
        Assert.Equal(28, decoded.Scale);
    }

    [Fact]
    public void From_DecimalInputs_RetainActualScaleInsteadOfExpandingEveryValueTo28()
    {
        // Arrange
        const decimal input = 1.25m;

        // Act
        var result = (Reference: ExactDecimal.From(input)
            .Scale, Candidate: CompactDecimal.From(input)
            .Scale);

        // Assert
        Assert.Equal(2, result.Reference);
        Assert.Equal(2, result.Candidate);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void From_NativeMagnitudeBoundary_FitsTheCandidatesInitialInt128Form(
        bool negative
    )
    {
        // Arrange
        var input = negative
            ? decimal.MinValue
            : decimal.MaxValue;

        // Act
        var result = CompactDecimal.From(input);

        // Assert
        Assert.False(result.Coefficient.IsExpanded);
        Assert.Equal(input, result.ToDecimal());
    }

    [Theory]
    [InlineData(29, false)]
    [InlineData(29, true)]
    [InlineData(255, false)]
    [InlineData(255, true)]
    public void From_UnsupportedInternalDecimalScale_IsRejected(
        byte scale,
        bool compact
    )
    {
        // Arrange
        var coefficient = BigInteger.One;

        // Act
        var error = Record.Exception(() => compact
            ? new CompactDecimal(CompactInteger.From(1), scale)
            : new ExactDecimal(coefficient, scale));

        // Assert
        Assert.IsType<ArgumentOutOfRangeException>(error);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void MultiplyPositive_ScaleMultiplier_MustBePositive(
        long factor
    )
    {
        // Arrange
        var input = CompactInteger.From(1);

        // Act
        var error = Record.Exception(() => input.MultiplyPositive(factor));

        // Assert
        Assert.IsType<ArgumentOutOfRangeException>(error);
    }

    [Theory]
    [InlineData(long.MinValue, -1, false)]
    [InlineData(long.MinValue, 0, true)]
    [InlineData(long.MaxValue, 0, true)]
    [InlineData(long.MaxValue, 1, false)]
    [InlineData(0, 0, true)]
    public void TryToInt64_ProvisionalIntegerProjection_PreservesExactBoundaryAndResetsFailureOutput(
        long boundary,
        int adjustment,
        bool representable
    )
    {
        // Arrange
        var exact = new ExactInteger((BigInteger)boundary + adjustment);

        // Act
        var success = exact.TryToInt64(out var value);

        // Assert
        Assert.Equal(representable, success);
        Assert.Equal(
            representable
                ? boundary
                : 0,
            value);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    public void TryToDecimal_ProvisionalDecimalProjection_UsesTheSameExactRepresentabilityRule(
        int scenario
    )
    {
        // Arrange
        var maximum = (BigInteger.One << 96) - 1;
        var input = scenario switch
        {
            0 => (Coefficient: maximum, Scale: (byte)0, Fits: true, Expected: decimal.MaxValue),
            1 => (Coefficient: -maximum * 10, Scale: (byte)1, Fits: true, Expected: decimal.MinValue),
            2 => (Coefficient: maximum + 1, Scale: (byte)0, Fits: false, Expected: 0m),
            3 => (Coefficient: maximum * 100 + 10, Scale: (byte)2, Fits: false, Expected: 0m),
            4 => (Coefficient: BigInteger.One, Scale: (byte)28, Fits: true,
                Expected: 0.0000000000000000000000000001m),
            5 => (Coefficient: -BigInteger.One, Scale: (byte)28, Fits: true,
                Expected: -0.0000000000000000000000000001m),
            _ => (Coefficient: BigInteger.Zero, Scale: (byte)28, Fits: true, Expected: 0m),
        };

        var exact = new ExactDecimal(input.Coefficient, input.Scale);

        // Act
        var success = exact.TryToDecimal(out var value);

        // Assert
        Assert.Equal(input.Fits, success);
        Assert.Equal(input.Expected, value);
    }

    [Fact]
    public void TryToDecimal_ProvisionalDecimalProjection_DoesNotTurnInvalidScaleConfigurationIntoFalse()
    {
        // Arrange
        var zero = BigInteger.Zero;

        // Act
        var error = Record.Exception(() => DecimalCoefficient.TryToDecimal(zero, 29, out _));

        // Assert
        Assert.IsType<ArgumentOutOfRangeException>(error);
    }

    /// <summary>Observes one numeric-equality contract without sharing arithmetic with the expected values.</summary>
    private static (int Order, bool Equal, int LeftHash, int RightHash) CompareExactDecimals(
        ExactDecimal left,
        ExactDecimal right
    ) => (left.CompareTo(right), left.Equals(right), left.GetHashCode(), right.GetHashCode());

    /// <summary>Observes the same candidate contract for varied scale and representation states.</summary>
    private static (int Order, bool Equal, int LeftHash, int RightHash) CompareCompactDecimals(
        CompactDecimal left,
        CompactDecimal right
    ) => (left.CompareTo(right), left.Equals(right), left.GetHashCode(), right.GetHashCode());

    /// <summary>Builds independent native integer fixtures without hardware or random inputs.</summary>
    private static TheoryData<long, bool> CreateIntegerValues()
    {
        var inputs = new[]
        {
            long.MinValue,
            long.MaxValue,
            int.MinValue,
            int.MaxValue,
            -1L,
            0L,
            1L,
        };

        var cases = new TheoryData<long, bool>();

        foreach (var input in inputs)
        {
            cases.Add(input, false);
            cases.Add(input, true);
        }

        return cases;
    }

    /// <summary>Builds fixtures whose literal values do not depend on the production decimal decoder.</summary>
    private static TheoryData<decimal, bool> CreateDecimalValues()
    {
        var inputs = new[]
        {
            decimal.MinValue,
            decimal.MaxValue,
            0m,
            1m,
            -1m,
            0.1m,
            -0.1m,
            0.0000000000000000000000000001m,
            -0.0000000000000000000000000001m,
            12345678901234567890.123456789m,
        };

        var cases = new TheoryData<decimal, bool>();

        foreach (var input in inputs)
        {
            cases.Add(input, false);
            cases.Add(input, true);
        }

        return cases;
    }

    /// <summary>Supplies literal sums; reference/candidate agreement alone is not their oracle.</summary>
    private static TheoryData<decimal, decimal, decimal, bool> CreateDecimalSums()
    {
        var values = new (decimal Left, decimal Right, decimal Expected)[]
        {
            (0.1m, 0.2m, 0.3m),
            (1.25m, -2.5m, -1.25m),
            (decimal.MinValue, decimal.MaxValue, 0m),
            (0.0000000000000000000000000001m, -0.0000000000000000000000000001m, 0m),
            (12345.6789m, 0.0001m, 12345.679m),
        };

        var cases = new TheoryData<decimal, decimal, decimal, bool>();

        foreach (var value in values)
        {
            cases.Add(value.Left, value.Right, value.Expected, false);
            cases.Add(value.Left, value.Right, value.Expected, true);
        }

        return cases;
    }
}
