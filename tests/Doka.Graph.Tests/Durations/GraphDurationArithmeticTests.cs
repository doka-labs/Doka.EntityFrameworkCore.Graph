namespace Doka.Graph.Tests;

/// <summary>Checks single-edge duration arithmetic against unnormalized BigInteger rational expectations.</summary>
public sealed class GraphDurationArithmeticTests
{
    /// <summary>Provides raw rationals, negative fractions, nontrivial origins and reducible rates.</summary>
    public static TheoryData<long, long, long, long, long> RationalCases { get; } = CreateRationalCases();

    /// <summary>Provides native-limit coefficient combinations without candidate range calculations.</summary>
    public static TheoryData<long, long, long, long, long> BoundaryCases { get; } = new()
    {
        { long.MaxValue, 0, long.MaxValue, long.MaxValue, DateTime.MaxValue.Ticks },
        { long.MinValue, 0, long.MaxValue, 1, DateTime.MaxValue.Ticks },
        { long.MaxValue, DateTime.MaxValue.Ticks, long.MinValue, long.MaxValue, 0 },
        { long.MinValue, 0, long.MinValue, long.MaxValue, DateTime.MaxValue.Ticks },
        { 0, DateTime.MaxValue.Ticks, long.MinValue, long.MaxValue - 1, 0 },
    };

    [Theory]
    [MemberData(nameof(RationalCases))]
    [MemberData(nameof(BoundaryCases))]
    public void EvaluateTicks_AffineEvaluation_MatchesTheIndependentRawRational(
        long basis,
        long origin,
        long change,
        long elapsed,
        long departure
    )
    {
        // Arrange
        var numerator = GraphDurationTestFixtures.Numerator(basis, origin, change, elapsed, departure);
        var expected = numerator.Sign < 0
            ? BigInteger.Zero
            : GraphDurationTestFixtures.Ceiling(numerator, elapsed);

        var function = GraphDurationArithmetic.Affine(
            TimeSpan.FromTicks(basis),
            GraphDurationTestFixtures.Utc(origin),
            change,
            elapsed);

        Int128? actual = null;

        // Act
        var error = Record.Exception(() => actual = GraphDurationArithmetic.EvaluateTicks(in function, departure));

        // Assert
        if (numerator.Sign < 0)
        {
            var failure = Assert.IsType<GraphDurationException>(error);
            Assert.Equal(GraphDurationFailureReason.NegativeDuration, failure.DurationReason);
            Assert.Null(actual);
        }
        else
        {
            Assert.Null(error);
            Assert.Equal(expected, Assert.IsType<Int128>(actual));
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(long.MaxValue)]
    public void ConstantTicks_DirectConstants_NeedNoProfileAndPreserveAllTicks(
        long ticks
    )
    {
        // Arrange
        var value = TimeSpan.FromTicks(ticks);

        // Act
        var actual = GraphDurationArithmetic.ConstantTicks(value);

        // Assert
        Assert.Equal(ticks, actual);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(long.MinValue)]
    public void ConstantTicks_NegativeActualConstants_FailWithTheDurationContractReason(
        long ticks
    )
    {
        // Arrange
        var value = TimeSpan.FromTicks(ticks);

        // Act
        var error = Record.Exception(() => GraphDurationArithmetic.ConstantTicks(value));

        // Assert
        var failure = Assert.IsType<GraphDurationException>(error);
        Assert.Equal(GraphDurationFailureReason.NegativeDuration, failure.DurationReason);
        Assert.Equal(GraphErrorCode.InvalidData, failure.Code);
    }

    [Fact]
    public void EvaluateTicks_A_CompleteThreeHalvesDurationIsRoundedUpOnce()
    {
        // Arrange
        var function = GraphDurationArithmetic.Affine(TimeSpan.FromTicks(1), GraphDurationTestFixtures.Utc(0), 1, 2);

        // Act
        var actual = GraphDurationArithmetic.EvaluateTicks(in function, 1);

        // Assert
        Assert.Equal(2, actual);
    }

    [Fact]
    public void ArrivalTicks_ACaller_DoesNotLoseAnExactArrivalOutsideTheDateTimeRange()
    {
        // Arrange
        var function = GraphDurationArithmetic.Constant(TimeSpan.MaxValue);
        var departure = DateTime.MaxValue.Ticks;
        var expected = (BigInteger)departure + long.MaxValue;

        // Act
        var actual = GraphDurationArithmetic.ArrivalTicks(in function, departure);

        // Assert
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void Affine_MinimumLongRate_CanBeReducedWithoutTakingItsLongMagnitude()
    {
        // Arrange
        var origin = GraphDurationTestFixtures.Utc(0);

        // Act
        var function = GraphDurationArithmetic.Affine(TimeSpan.Zero, origin, long.MinValue, long.MaxValue - 1);

        // Assert
        Assert.Equal(long.MinValue / 2, function.ChangeTicks);
        Assert.Equal((long.MaxValue - 1) / 2, function.ElapsedTicks);
    }

    [Fact]
    public void EqualAt_OneTickRawEquality_DoesNotCrossMultiplyFullWideNumerators()
    {
        // Arrange
        var origin = GraphDurationTestFixtures.Utc(DateTime.MaxValue.Ticks);
        var left = GraphDurationArithmetic.Affine(TimeSpan.MaxValue, origin, long.MinValue, long.MaxValue);
        var right = GraphDurationArithmetic.Constant(TimeSpan.MaxValue);

        // Act
        var actual = GraphDurationArithmetic.EqualAt(in left, in right, origin.Ticks);

        // Assert
        Assert.True(actual);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(long.MaxValue)]
    public void TryProject_NativeProjection_PreservesEveryRepresentableBoundary(
        long ticks
    )
    {
        // Arrange
        var input = (Int128)ticks;

        // Act
        var success = GraphDurationArithmetic.TryProject(input, out var actual);

        // Assert
        Assert.True(success);
        Assert.Equal(TimeSpan.FromTicks(ticks), actual);
    }

    [Fact]
    public void TryProject_AValidLargeIntermediate_HasANonthrowingProjectionFailure()
    {
        // Arrange
        var input = (Int128)long.MaxValue + 1;

        // Act
        var success = GraphDurationArithmetic.TryProject(input, out var actual);

        // Assert
        Assert.False(success);
        Assert.Equal(TimeSpan.Zero, actual);
    }

    [Fact]
    public void Project_ExplicitProjection_RetainsADistinctRepresentabilityFailure()
    {
        // Arrange
        var input = (Int128)long.MaxValue + 1;

        // Act
        var error = Record.Exception(() => GraphDurationArithmetic.Project(input));

        // Assert
        var failure = Assert.IsType<GraphDurationException>(error);
        Assert.Equal(GraphDurationFailureReason.NotRepresentable, failure.DurationReason);
        Assert.Equal(GraphErrorCode.ResultNotRepresentable, failure.Code);
    }

    private static TheoryData<long, long, long, long, long> CreateRationalCases()
    {
        var cases = new TheoryData<long, long, long, long, long>();

        for (var basis = -4; basis <= 6; basis++)
        {
            for (var change = -5; change <= 5; change++)
            {
                for (var elapsed = 1; elapsed <= 5; elapsed++)
                {
                    for (var origin = 0; origin <= 3; origin++)
                    {
                        for (var departure = 0; departure <= 7; departure++)
                        {
                            cases.Add(basis, origin, change, elapsed, departure);
                        }
                    }
                }
            }
        }

        return cases;
    }
}
