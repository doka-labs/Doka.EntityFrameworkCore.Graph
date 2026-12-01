namespace Doka.Graph.Tests;

public sealed partial class GraphTimePolicyTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(9)]
    public void NormalizeStored_TickPrecision_PreservesFineUtcInput(
        int ticks
    )
    {
        // Arrange
        var input = s_originUtc.AddTicks(ticks);

        // Act
        var result = GraphTimePolicy.Ticks.NormalizeStored(input);

        // Assert
        Assert.Equal(input, result);
        Assert.Equal(DateTimeKind.Utc, result.Kind);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    public void NormalizeStored_MicrosecondStorage_FloorsEachFineTickWithinTheSameMicrosecond(
        int fineTicks
    )
    {
        // Arrange
        var input = s_originUtc.AddTicks(20 + fineTicks);
        var expected = s_originUtc.AddTicks(20);

        // Act
        var result = GraphTimePolicy.Microseconds.NormalizeStored(input);

        // Assert
        Assert.Equal(expected, result);
        Assert.Equal(DateTimeKind.Utc, result.Kind);
    }

    [Fact]
    public void NormalizeStored_StoredNormalization_IsIdempotent()
    {
        // Arrange
        var input = s_originUtc.AddTicks(37);

        // Act
        var result = GraphTimePolicy.Microseconds.NormalizeStored(
            GraphTimePolicy.Microseconds.NormalizeStored(input));

        // Assert
        Assert.Equal(s_originUtc.AddTicks(30), result);
    }

    [Fact]
    public void NormalizeStored_CustomInterpretation_RunsBeforeStoredPrecisionProjection()
    {
        // Arrange
        var input = DateTime.SpecifyKind(s_originUtc, DateTimeKind.Unspecified);
        var policy = new GraphTimePolicy(
            GraphTimePrecision.Microseconds,
            inputConverter: static value => DateTime.SpecifyKind(value.AddTicks(7), DateTimeKind.Utc));

        // Act
        var result = policy.NormalizeStored(input);

        // Assert
        Assert.Equal(s_originUtc, result);
    }

    [Fact]
    public void NormalizeStored_NormalizingAgain_DoesNotReapplyTheCustomInputConverter()
    {
        // Arrange
        var calls = 0;
        var policy = new GraphTimePolicy(
            GraphTimePrecision.Microseconds,
            inputConverter: value =>
            {
                calls++;

                return DateTime.SpecifyKind(
                    value
                        .AddHours(-2)
                        .AddTicks(7),
                    DateTimeKind.Utc);
            });

        var input = DateTime.SpecifyKind(s_originUtc, DateTimeKind.Unspecified);

        // Act
        var result = policy.NormalizeStored(policy.NormalizeStored(input));

        // Assert
        Assert.Equal(s_originUtc.AddHours(-2), result);
        Assert.Equal(1, calls);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(10)]
    public void NormalizeStored_StrictMicrosecondPolicy_AcceptsExactlyRepresentableValues(
        int ticks
    )
    {
        // Arrange
        var input = s_originUtc.AddTicks(ticks);
        var policy = new GraphTimePolicy(GraphTimePrecision.Microseconds, GraphTimePrecisionLoss.Reject);

        // Act
        var result = policy.NormalizeStored(input);

        // Assert
        Assert.Equal(input, result);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(9)]
    public void NormalizeStored_StrictMicrosecondPolicy_ClassifiesFinerScalarInput(
        int fineTicks
    )
    {
        // Arrange
        var input = s_originUtc.AddTicks(fineTicks);
        var policy = new GraphTimePolicy(GraphTimePrecision.Microseconds, GraphTimePrecisionLoss.Reject);

        // Act
        var error = Record.Exception(() => policy.NormalizeStored(input));

        // Assert
        var failure = Assert.IsType<GraphTimeException>(error);
        Assert.Equal(GraphTimeFailureReason.PrecisionLoss, failure.Reason);
        Assert.Equal(input, failure.OriginalValue);
        Assert.Equal(s_originUtc, failure.EffectiveValue);
        Assert.Null(failure.OriginalWindow);
        Assert.Null(failure.EffectiveWindow);
    }

    [Fact]
    public void NormalizeStored_StrictTickPolicy_DoesNotInventAMicrosecondRestriction()
    {
        // Arrange
        var input = s_originUtc.AddTicks(7);
        var policy = new GraphTimePolicy(GraphTimePrecision.Ticks, GraphTimePrecisionLoss.Reject);

        // Act
        var result = policy.NormalizeStored(input);

        // Assert
        Assert.Equal(input, result);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NormalizeStored_UtcScalarExtrema_AreFlooredWithoutOverflowOrSentinelSubstitution(
        bool maximum
    )
    {
        // Arrange
        var input = DateTime.SpecifyKind(
            maximum
                ? DateTime.MaxValue
                : DateTime.MinValue,
            DateTimeKind.Utc);

        var expected = maximum
            ? new DateTime(DateTime.MaxValue.Ticks - 9, DateTimeKind.Utc)
            : input;

        // Act
        var result = GraphTimePolicy.Microseconds.NormalizeStored(input);

        // Assert
        Assert.Equal(expected, result);
        Assert.Equal(DateTimeKind.Utc, result.Kind);
    }

    [Fact]
    public void NormalizeStored_StrictMicrosecondPolicy_ReportsTheMaximumValuePrecisionLossWithoutOverflow()
    {
        // Arrange
        var input = DateTime.SpecifyKind(DateTime.MaxValue, DateTimeKind.Utc);
        var policy = new GraphTimePolicy(GraphTimePrecision.Microseconds, GraphTimePrecisionLoss.Reject);

        // Act
        var error = Record.Exception(() => policy.NormalizeStored(input));

        // Assert
        var failure = Assert.IsType<GraphTimeException>(error);
        Assert.Equal(GraphTimeFailureReason.PrecisionLoss, failure.Reason);
        Assert.Equal(new DateTime(DateTime.MaxValue.Ticks - 9, DateTimeKind.Utc), failure.EffectiveValue);
    }
}
