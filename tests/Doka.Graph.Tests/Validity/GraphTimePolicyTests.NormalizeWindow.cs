namespace Doka.Graph.Tests;

public sealed partial class GraphTimePolicyTests
{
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
    public void NormalizeWindow_SubMicrosecondUtcTimeAndTheExistingUtcConverter_NeedNoPrecisionPreparation()
    {
        // Arrange
        var input = new DateTime(
            2026,
            12,
            11,
            8,
            30,
            15,
            DateTimeKind.Utc).AddTicks(1_234_567);

        var end = input.AddSeconds(1);
        var window = new GraphTimeWindow(input, end);

        // Act
        var result = GraphTimePolicy.Microseconds.NormalizeWindow(window);

        // Assert
        var actualStart = Assert.IsType<DateTime>(result.Start);
        var actualEnd = Assert.IsType<DateTime>(result.End);
        Assert.Equal(DateTimeKind.Utc, actualStart.Kind);
        Assert.Equal(DateTimeKind.Utc, actualEnd.Kind);
        Assert.Equal(input.Ticks - 7, actualStart.Ticks);
        Assert.Equal(end.Ticks - 7, actualEnd.Ticks);
    }
}
