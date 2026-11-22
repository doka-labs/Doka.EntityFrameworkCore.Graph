namespace Doka.Graph.Tests;

/// <summary>Checks UTC interpretation and stored precision independently from persistence.</summary>
public sealed class GraphTimePolicyTests
{
    private static readonly DateTime s_originUtc = new(
        2026,
        10,
        1,
        12,
        0,
        0,
        DateTimeKind.Utc);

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

    [Theory]
    [InlineData(1)]
    [InlineData(9)]
    public void ToUtc_AQueryInstant_KeepsTicksEvenUnderMicrosecondStoragePolicy(
        int fineTicks
    )
    {
        // Arrange
        var input = s_originUtc.AddTicks(fineTicks);

        // Act
        var result = GraphTimePolicy.Microseconds.ToUtc(input);

        // Assert
        Assert.Equal(input.Ticks, result.Ticks);
        Assert.Equal(DateTimeKind.Utc, result.Kind);
    }

    [Theory]
    [InlineData(DateTimeKind.Unspecified)]
    [InlineData(DateTimeKind.Local)]
    public void ToUtc_DefaultInputInterpretation_MatchesTheFrameworkContract(
        DateTimeKind kind
    )
    {
        // Arrange
        var input = DateTime.SpecifyKind(s_originUtc.AddTicks(7), kind);
        var expected = input.ToUniversalTime();

        // Act
        var result = GraphTimePolicy.Ticks.ToUtc(input);

        // Assert
        Assert.Equal(expected.Ticks, result.Ticks);
        Assert.Equal(DateTimeKind.Utc, result.Kind);
    }

    [Fact]
    public void ToUtc_AlreadyUtcInput_BypassesCustomInterpretation()
    {
        // Arrange
        var policy = new GraphTimePolicy(
            inputConverter: static _ =>
                throw new InvalidOperationException("A definite UTC instant must not be reinterpreted."));

        var input = s_originUtc.AddTicks(7);

        // Act
        var result = policy.ToUtc(input);

        // Assert
        Assert.Equal(input, result);
        Assert.Equal(DateTimeKind.Utc, result.Kind);
    }

    [Theory]
    [InlineData(-330)]
    [InlineData(0)]
    [InlineData(330)]
    public void ToUtc_OffsetInput_RetainsItsMomentAndTicks(
        int offsetMinutes
    )
    {
        // Arrange
        var input = new DateTimeOffset(s_originUtc.AddTicks(7)).ToOffset(TimeSpan.FromMinutes(offsetMinutes));

        // Act
        var result = GraphTimePolicy.ToUtc(input);

        // Assert
        Assert.Equal(s_originUtc.AddTicks(7), result);
        Assert.Equal(DateTimeKind.Utc, result.Kind);
    }

    [Fact]
    public void ToUtc_CustomInterpretation_ReceivesTheOriginalNonUtcInputExactlyOnce()
    {
        // Arrange
        var input = DateTime.SpecifyKind(s_originUtc.AddTicks(7), DateTimeKind.Unspecified);
        var calls = new List<DateTime>();
        var policy = new GraphTimePolicy(
            inputConverter: value =>
            {
                calls.Add(value);

                return DateTime.SpecifyKind(value, DateTimeKind.Utc);
            });

        // Act
        var result = policy.ToUtc(input);

        // Assert
        Assert.Equal(s_originUtc.AddTicks(7), result);
        Assert.Equal(input, Assert.Single(calls));
        Assert.Equal(DateTimeKind.Unspecified, calls[0].Kind);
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

    [Fact]
    public void ToUtc_ConverterFailure_PreservesTheOriginalException()
    {
        // Arrange
        var failure = new InvalidOperationException("Explicit converter failure.");
        var input = DateTime.SpecifyKind(s_originUtc, DateTimeKind.Unspecified);
        var policy = new GraphTimePolicy(inputConverter: _ => throw failure);

        // Act
        var error = Record.Exception(() => policy.ToUtc(input));

        // Assert
        Assert.Same(failure, error);
    }

    [Theory]
    [InlineData(DateTimeKind.Local)]
    [InlineData(DateTimeKind.Unspecified)]
    public void ToUtc_ConverterOutput_MustBeExplicitlyUtc(
        DateTimeKind outputKind
    )
    {
        // Arrange
        var input = DateTime.SpecifyKind(s_originUtc, DateTimeKind.Unspecified);
        var converted = DateTime.SpecifyKind(s_originUtc.AddHours(-2), outputKind);
        var policy = new GraphTimePolicy(inputConverter: _ => converted);

        // Act
        var error = Record.Exception(() => policy.ToUtc(input));

        // Assert
        var failure = Assert.IsType<GraphTimeException>(error);
        Assert.Equal(GraphTimeFailureReason.ConverterDidNotReturnUtc, failure.Reason);
        Assert.Equal(input, failure.OriginalValue);
        Assert.Equal(converted, failure.EffectiveValue);
        Assert.Equal(
            outputKind,
            Assert.IsType<DateTime>(failure.EffectiveValue)
                .Kind);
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
    [InlineData(-1)]
    [InlineData(2)]
    [InlineData(int.MaxValue)]
    public void Constructor_UnknownPrecision_IsRejectedAtConfigurationBoundary(
        int rawPrecision
    )
    {
        // Arrange
        var precision = (GraphTimePrecision)rawPrecision;

        // Act
        var error = Record.Exception(() => new GraphTimePolicy(precision));

        // Assert
        var failure = Assert.IsType<ArgumentOutOfRangeException>(error);
        Assert.Equal("precision", failure.ParamName);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(2)]
    [InlineData(int.MaxValue)]
    public void Constructor_UnknownPrecisionLossPolicy_IsRejectedAtConfigurationBoundary(
        int rawPrecisionLoss
    )
    {
        // Arrange
        var precisionLoss = (GraphTimePrecisionLoss)rawPrecisionLoss;

        // Act
        var error = Record.Exception(() => new GraphTimePolicy(precisionLoss: precisionLoss));

        // Assert
        var failure = Assert.IsType<ArgumentOutOfRangeException>(error);
        Assert.Equal("precisionLoss", failure.ParamName);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void NormalizeWindow_ExplicitlyUnboundedSides_RemainDistinctFromFiniteBounds(
        bool hasStart,
        bool hasEnd
    )
    {
        // Arrange
        var input = new GraphTimeWindow(
            hasStart
                ? s_originUtc.AddTicks(7)
                : null,
            hasEnd
                ? s_originUtc.AddTicks(38)
                : null);

        var expected = new GraphTimeWindow(
            hasStart
                ? s_originUtc
                : null,
            hasEnd
                ? s_originUtc.AddTicks(30)
                : null);

        // Act
        var result = GraphTimePolicy.Microseconds.NormalizeWindow(input);

        // Assert
        Assert.Equal(expected, result);
    }

    [Fact]
    public void NormalizeWindow_NormalizingAWindow_ConvertsEachFiniteBoundOnce()
    {
        // Arrange
        var calls = 0;
        var policy = new GraphTimePolicy(
            GraphTimePrecision.Microseconds,
            inputConverter: value =>
            {
                calls++;

                return DateTime.SpecifyKind(value, DateTimeKind.Utc);
            });

        var input = new GraphTimeWindow(
            DateTime.SpecifyKind(s_originUtc.AddTicks(7), DateTimeKind.Unspecified),
            DateTime.SpecifyKind(s_originUtc.AddTicks(38), DateTimeKind.Unspecified));

        // Act
        var result = policy.NormalizeWindow(input);

        // Assert
        Assert.Equal(new GraphTimeWindow(s_originUtc, s_originUtc.AddTicks(30)), result);
        Assert.Equal(2, calls);
    }

    [Fact]
    public void NormalizeWindow_AWindowWithoutFiniteBounds_DoesNotInvokeAnInputConverter()
    {
        // Arrange
        var policy = new GraphTimePolicy(
            inputConverter: static _ =>
                throw new InvalidOperationException("An unbounded side has no input to convert."));

        var input = default(GraphTimeWindow);

        // Act
        var result = policy.NormalizeWindow(input);

        // Assert
        Assert.Null(result.Start);
        Assert.Null(result.End);
    }

    [Fact]
    public void NormalizeWindow_Initially_EmptyWindowIsRejectedBeforePrecisionIsLost()
    {
        // Arrange
        var input = new GraphTimeWindow(s_originUtc.AddTicks(7), s_originUtc.AddTicks(7));

        // Act
        var error = Record.Exception(() => GraphTimePolicy.Microseconds.NormalizeWindow(input));

        // Assert
        var failure = Assert.IsType<GraphTimeException>(error);
        Assert.Equal(GraphTimeFailureReason.EmptyWindow, failure.Reason);
        Assert.Equal(input, failure.OriginalWindow);
        Assert.Equal(input, failure.EffectiveWindow);
    }

    [Fact]
    public void NormalizeWindow_ReversedWindow_CannotBeHiddenByFlooringBothBoundsToTheSameValue()
    {
        // Arrange
        var input = new GraphTimeWindow(s_originUtc.AddTicks(8), s_originUtc.AddTicks(2));

        // Act
        var error = Record.Exception(() => GraphTimePolicy.Microseconds.NormalizeWindow(input));

        // Assert
        var failure = Assert.IsType<GraphTimeException>(error);
        Assert.Equal(GraphTimeFailureReason.ReversedWindow, failure.Reason);
        Assert.Equal(input, failure.OriginalWindow);
        Assert.Equal(input, failure.EffectiveWindow);
    }

    [Fact]
    public void NormalizeWindow_SixHundredNanosecondWindow_HasADistinctNormalizationCollapse()
    {
        // Arrange
        var input = new GraphTimeWindow(s_originUtc.AddTicks(2), s_originUtc.AddTicks(8));

        // Act
        var error = Record.Exception(() => GraphTimePolicy.Microseconds.NormalizeWindow(input));

        // Assert
        var failure = Assert.IsType<GraphTimeException>(error);
        Assert.Equal(GraphTimeFailureReason.CollapsedWindow, failure.Reason);
        Assert.Equal(input, failure.OriginalWindow);
        Assert.Equal(new GraphTimeWindow(s_originUtc, s_originUtc), failure.EffectiveWindow);
    }

    [Fact]
    public void NormalizeWindow_ASubmicrosecondWindowCrossingAStoredBoundary_RemainsNonempty()
    {
        // Arrange
        var input = new GraphTimeWindow(s_originUtc.AddTicks(9), s_originUtc.AddTicks(11));

        // Act
        var result = GraphTimePolicy.Microseconds.NormalizeWindow(input);

        // Assert
        Assert.Equal(new GraphTimeWindow(s_originUtc, s_originUtc.AddTicks(10)), result);
    }

    [Fact]
    public void NormalizeWindow_TickPrecision_RetainsTheSameSixHundredNanosecondWindow()
    {
        // Arrange
        var input = new GraphTimeWindow(s_originUtc.AddTicks(2), s_originUtc.AddTicks(8));

        // Act
        var result = GraphTimePolicy.Ticks.NormalizeWindow(input);

        // Assert
        Assert.Equal(input, result);
    }

    [Theory]
    [InlineData(8, 2, GraphTimeFailureReason.ReversedWindow)]
    [InlineData(7, 7, GraphTimeFailureReason.EmptyWindow)]
    public void NormalizeWindow_IntervalOrdering_IsValidatedBeforeTheStrictPrecisionRule(
        int startTicks,
        int endTicks,
        GraphTimeFailureReason reason
    )
    {
        // Arrange
        var input = new GraphTimeWindow(s_originUtc.AddTicks(startTicks), s_originUtc.AddTicks(endTicks));
        var policy = new GraphTimePolicy(GraphTimePrecision.Microseconds, GraphTimePrecisionLoss.Reject);

        // Act
        var error = Record.Exception(() => policy.NormalizeWindow(input));

        // Assert
        Assert.Equal(
            reason,
            Assert.IsType<GraphTimeException>(error)
                .Reason);
    }

    [Fact]
    public void NormalizeWindow_StrictWindowFailure_RetainsItsOriginalAndWouldBeNormalizedBounds()
    {
        // Arrange
        var input = new GraphTimeWindow(s_originUtc.AddTicks(7), s_originUtc.AddTicks(21));
        var policy = new GraphTimePolicy(GraphTimePrecision.Microseconds, GraphTimePrecisionLoss.Reject);

        // Act
        var error = Record.Exception(() => policy.NormalizeWindow(input));

        // Assert
        var failure = Assert.IsType<GraphTimeException>(error);
        Assert.Equal(GraphTimeFailureReason.PrecisionLoss, failure.Reason);
        Assert.Equal(input, failure.OriginalWindow);
        Assert.Equal(new GraphTimeWindow(s_originUtc, s_originUtc.AddTicks(20)), failure.EffectiveWindow);
        Assert.Equal(input.Start, failure.OriginalValue);
        Assert.Equal(s_originUtc, failure.EffectiveValue);
    }

    [Fact]
    public void NormalizeWindow_StrictWindowValidationAlso_ChecksItsFiniteEnd()
    {
        // Arrange
        var input = new GraphTimeWindow(s_originUtc, s_originUtc.AddTicks(11));
        var policy = new GraphTimePolicy(GraphTimePrecision.Microseconds, GraphTimePrecisionLoss.Reject);

        // Act
        var error = Record.Exception(() => policy.NormalizeWindow(input));

        // Assert
        var failure = Assert.IsType<GraphTimeException>(error);
        Assert.Equal(GraphTimeFailureReason.PrecisionLoss, failure.Reason);
        Assert.Equal(input.End, failure.OriginalValue);
        Assert.Equal(s_originUtc.AddTicks(10), failure.EffectiveValue);
    }

    [Fact]
    public void NormalizeWindow_StrictPrecision_DoesNotReplaceCollapseWithAnEmptySuccessfulWindow()
    {
        // Arrange
        var input = new GraphTimeWindow(s_originUtc.AddTicks(2), s_originUtc.AddTicks(8));
        var policy = new GraphTimePolicy(GraphTimePrecision.Microseconds, GraphTimePrecisionLoss.Reject);

        // Act
        var error = Record.Exception(() => policy.NormalizeWindow(input));

        // Assert
        Assert.Equal(
            GraphTimeFailureReason.PrecisionLoss,
            Assert.IsType<GraphTimeException>(error)
                .Reason);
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
    public void NormalizeWindow_ExplicitFiniteExtrema_RemainBoundsRatherThanUnboundedSides()
    {
        // Arrange
        var minimum = DateTime.SpecifyKind(DateTime.MinValue, DateTimeKind.Utc);
        var maximum = DateTime.SpecifyKind(DateTime.MaxValue, DateTimeKind.Utc);
        var input = new GraphTimeWindow(minimum, maximum);

        // Act
        var result = GraphTimePolicy.Ticks.NormalizeWindow(input);

        // Assert
        Assert.Equal(minimum, result.Start);
        Assert.Equal(maximum, result.End);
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

    [Fact]
    public void NormalizeWindow_WindowOrder_UsesConvertedUtcInstantsRatherThanUnmarkedWallTimes()
    {
        // Arrange
        var policy = new GraphTimePolicy(
            inputConverter: static value =>
                DateTime.SpecifyKind(value.AddHours(-2), DateTimeKind.Utc));

        var input = new GraphTimeWindow(
            DateTime.SpecifyKind(s_originUtc, DateTimeKind.Unspecified),
            s_originUtc.AddHours(-1));

        // Act
        var result = policy.NormalizeWindow(input);

        // Assert
        Assert.Equal(new GraphTimeWindow(s_originUtc.AddHours(-2), s_originUtc.AddHours(-1)), result);
    }

    [Fact]
    public void NormalizeWindow_ConvertedReversedWindow_IsRejectedEvenWhenRawWallTimesAreOrdered()
    {
        // Arrange
        var policy = new GraphTimePolicy(
            inputConverter: static value =>
                DateTime.SpecifyKind(value.AddHours(1), DateTimeKind.Utc));

        var input = new GraphTimeWindow(
            DateTime.SpecifyKind(s_originUtc, DateTimeKind.Unspecified),
            s_originUtc.AddMinutes(30));

        // Act
        var error = Record.Exception(() => policy.NormalizeWindow(input));

        // Assert
        var failure = Assert.IsType<GraphTimeException>(error);
        Assert.Equal(GraphTimeFailureReason.ReversedWindow, failure.Reason);
        Assert.Equal(input, failure.OriginalWindow);
        Assert.Equal(new GraphTimeWindow(s_originUtc.AddHours(1), s_originUtc.AddMinutes(30)), failure.EffectiveWindow);
    }

    [Fact]
    public void NormalizeWindow_NormalUtcNowAndTheExistingUtcConverter_NeedNoPrecisionPreparation()
    {
        // Arrange
        var input = DateTime.UtcNow.ToUniversalTime();
        var end = input.AddSeconds(1);
        var window = new GraphTimeWindow(input, end);

        // Act
        var result = GraphTimePolicy.Microseconds.NormalizeWindow(window);

        // Assert
        var actualStart = Assert.IsType<DateTime>(result.Start);
        var actualEnd = Assert.IsType<DateTime>(result.End);
        Assert.Equal(DateTimeKind.Utc, actualStart.Kind);
        Assert.Equal(DateTimeKind.Utc, actualEnd.Kind);
        Assert.InRange(input.Ticks - actualStart.Ticks, 0, 9);
        Assert.InRange(end.Ticks - actualEnd.Ticks, 0, 9);
        Assert.True(actualStart < actualEnd);
    }
}
