namespace Doka.Graph.Tests;

public sealed class CalendarClockMapTests
{
    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    public void Invert_EveryPointInTinyRawTickDomain_MatchesIndependentLiteralIntervals(
        long offset
    )
    {
        // Arrange
        var origin = new DateTime(
                2026,
                6,
                1,
                12,
                0,
                0,
                DateTimeKind.Utc).Ticks
            + 1234;

        var snapshot = CalendarZonePreparation.Capture(CalendarReferenceOracle.TickIsland(origin, offset));
        var execution = CalendarReferenceOracle.Scope();
        var map = new CalendarClockMap(snapshot, execution);
        CalendarReferenceOracle.OffsetInterval[] literal =
        [
            new(0, origin, 0),
            new(origin, origin + 3, offset),
            new(origin + 3, DateTime.MaxValue.Ticks + 1, 0),
        ];

        var observed = new List<(long[] Expected, long[] Actual)>();

        // Act
        for (var local = origin - 4; local <= origin + 8; local++)
        {
            var candidates = map.Invert(local, TestContext.Current.CancellationToken);
            observed.Add((CalendarReferenceOracle.Invert(local, literal), CalendarReferenceOracle.Copy(candidates)));
            candidates.Dispose();
        }

        // Assert
        for (var index = 0; index < observed.Count; index++)
        {
            Assert.Equal(observed[index].Expected, observed[index].Actual);
        }

        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, execution.ExaminedTransitions);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    public void FindGap_TinyGap_UsesExactConnectedImageEndpoints(
        long offset
    )
    {
        // Arrange
        var origin = new DateTime(
                2026,
                6,
                1,
                12,
                0,
                0,
                DateTimeKind.Utc).Ticks
            + 1234;

        var snapshot = CalendarZonePreparation.Capture(CalendarReferenceOracle.TickIsland(origin, offset));
        var execution = CalendarReferenceOracle.Scope();
        var map = new CalendarClockMap(snapshot, execution);
        var missing = offset > 0
            ? origin
            : origin + 2;

        // Act
        var gap = map.FindGap(missing, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(missing, gap.Start);
        Assert.Equal((Int128)missing + 1, gap.End);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public void Invert_ThreeRealInverses_AreClassifiedAndReleaseEarlierCandidates()
    {
        // Arrange
        var origin = new DateTime(
            2026,
            6,
            1,
            12,
            0,
            0,
            DateTimeKind.Utc).Ticks;

        var snapshot = CalendarZonePreparation.Capture(
            CalendarReferenceOracle.Steps(
                origin + 10,
                origin + 20,
                20,
                10,
                0));

        var execution = CalendarReferenceOracle.Scope();
        var map = new CalendarClockMap(snapshot, execution);

        // Act
        var error = Assert.Throws<GraphRecurrenceException>(() =>
        {
            var candidates = map.Invert(origin + 25, TestContext.Current.CancellationToken);
            candidates.Dispose();
        });

        // Assert
        Assert.Equal(GraphRecurrenceFailureReason.UnsupportedClockMap, error.Reason);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void Invert_CandidateAcquisitionFailure_CompensatesPreviouslyFoundInverse(
        long capacity
    )
    {
        // Arrange
        var snapshot = CalendarZonePreparation.Capture(CalendarReferenceOracle.Seasonal());
        var execution = CalendarReferenceOracle.Scope(capacity);
        var map = new CalendarClockMap(snapshot, execution);

        // Act
        var error = Assert.Throws<GraphBudgetExceededException>(() =>
        {
            var candidates = map.Invert(
                new DateTime(2026, 10, 25, 2, 30, 0).Ticks,
                TestContext.Current.CancellationToken);

            candidates.Dispose();
        });

        // Assert
        Assert.Equal(GraphBudgetKind.RetainedSearchStates, error.Budget);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Theory]
    [InlineData(GraphClockGap.Unspecified, GraphClockFold.Earlier)]
    [InlineData(GraphClockGap.Error, GraphClockFold.Unspecified)]
    [InlineData((GraphClockGap)99, GraphClockFold.Both)]
    [InlineData(GraphClockGap.Error, (GraphClockFold)99)]
    public void Resolve_ExplicitPolicies_AreRequiredEvenForUniqueClockValues(
        GraphClockGap gap,
        GraphClockFold fold
    )
    {
        // Arrange
        var execution = CalendarReferenceOracle.Scope();
        using var resolver = new CalendarClockResolver(CalendarZonePreparation.Capture(TimeZoneInfo.Utc), execution);

        // Act
        var error = Assert.Throws<GraphRecurrenceException>(() =>
        {
            var candidates = resolver.Resolve(
                new DateTime(2026, 1, 1),
                new GraphClockResolution(gap, fold),
                TestContext.Current.CancellationToken);

            candidates.Dispose();
        });

        // Assert
        Assert.Equal(GraphRecurrenceFailureReason.InvalidClockPolicy, error.Reason);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Invert_UtcAxisExtremes_HaveOneRealInverseWithoutClampedPlateaus(
        bool maximum
    )
    {
        // Arrange
        var execution = CalendarReferenceOracle.Scope();
        var map = new CalendarClockMap(CalendarZonePreparation.Capture(TimeZoneInfo.Utc), execution);
        var local = maximum
            ? DateTime.MaxValue.Ticks
            : 0;

        // Act
        var candidates = map.Invert(local, TestContext.Current.CancellationToken);
        var actual = CalendarReferenceOracle.Copy(candidates);
        candidates.Dispose();

        // Assert
        Assert.Equal(new[] { local }, actual);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public void GetUtcOffset_AValidInverse_IsNotRejectedByAnotherCoefficientsUnrelatedNativeFaultCell()
    {
        // Arrange
        var start = TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 2, 0, 0), 1, 1);
        var end = TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 3, 0, 0), 10, 25);
        var rule = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
            DateTime.MinValue,
            DateTime.MaxValue.Date,
            TimeSpan.FromHours(-10),
            start,
            end,
            TimeSpan.FromHours(24));

        var zone = TimeZoneInfo.CreateCustomTimeZone(
            "DeferredInverse",
            TimeSpan.Zero,
            "DeferredInverse",
            "Standard",
            "Daylight",
            [rule]);

        var snapshot = CalendarZonePreparation.Capture(zone);
        var execution = CalendarReferenceOracle.Scope();
        var map = new CalendarClockMap(snapshot, execution);
        var expected = new DateTime(
            2,
            1,
            1,
            0,
            0,
            0,
            DateTimeKind.Utc);

        var local = new DateTime(2, 1, 1, 14, 0, 0);

        // Act
        var actualOffset = zone.GetUtcOffset(expected);
        var candidates = map.Invert(local.Ticks, TestContext.Current.CancellationToken);
        var actual = CalendarReferenceOracle.Copy(candidates);
        candidates.Dispose();

        // Assert
        Assert.Equal(TimeSpan.FromHours(14), actualOffset);
        Assert.Equal(new[] { expected.Ticks }, actual);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public void GetUtcOffset_OneDiagnosticSlot_TransfersToALaterRealInverseWithoutAnExtraPeak()
    {
        // Arrange
        var start = TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 2, 0, 0), 3, 1);
        var end = TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 23, 0, 0), 12, 31);
        var rule = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
            DateTime.MinValue,
            DateTime.MaxValue.Date,
            TimeSpan.FromHours(10),
            start,
            end,
            TimeSpan.FromHours(-24));

        var zone = TimeZoneInfo.CreateCustomTimeZone(
            "LaterInverse",
            TimeSpan.Zero,
            "LaterInverse",
            "Standard",
            "Daylight",
            [rule]);

        var snapshot = CalendarZonePreparation.Capture(zone);
        var execution = CalendarReferenceOracle.Scope(1);
        var map = new CalendarClockMap(snapshot, execution);
        var expected = new DateTime(
            9998,
            12,
            31,
            14,
            0,
            0,
            DateTimeKind.Utc);

        var local = new DateTime(9998, 12, 31);

        // Act
        var actualOffset = zone.GetUtcOffset(expected);
        var candidates = map.Invert(local.Ticks, TestContext.Current.CancellationToken);
        var actual = CalendarReferenceOracle.Copy(candidates);
        var retained = execution.RetainedRecords;
        candidates.Dispose();

        // Assert
        Assert.Equal(TimeSpan.FromHours(-14), actualOffset);
        Assert.Equal(new[] { expected.Ticks }, actual);
        Assert.Equal(1, retained);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public void Invert_NeededNativeFault_KeepsItsOriginalObjectAndReleasesTheDiagnosticSlot()
    {
        // Arrange
        var start = TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 2, 0, 0), 1, 1);
        var end = TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 3, 0, 0), 10, 25);
        var rule = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
            DateTime.MinValue,
            DateTime.MaxValue.Date,
            TimeSpan.FromHours(-10),
            start,
            end,
            TimeSpan.FromHours(24));

        var zone = TimeZoneInfo.CreateCustomTimeZone(
            "NeededFault",
            TimeSpan.Zero,
            "NeededFault",
            "Standard",
            "Daylight",
            [rule]);

        var snapshot = CalendarZonePreparation.Capture(zone);
        var execution = CalendarReferenceOracle.Scope(1);
        var map = new CalendarClockMap(snapshot, execution);
        var thread = Environment.CurrentManagedThreadId;
        Exception? native = null;

        void CaptureNative(
            object? sender,
            FirstChanceExceptionEventArgs args
        )
        {
            if (Environment.CurrentManagedThreadId == thread
                && args.Exception is ArgumentOutOfRangeException)
            {
                native ??= args.Exception;
            }
        }

        AppDomain.CurrentDomain.FirstChanceException += CaptureNative;
        Exception? actual;

        // Act
        try
        {
            actual = Record.Exception(() =>
            {
                var candidates = map.Invert(new DateTime(1, 6, 1).Ticks, TestContext.Current.CancellationToken);
                candidates.Dispose();
            });
        }
        finally
        {
            AppDomain.CurrentDomain.FirstChanceException -= CaptureNative;
        }

        // Assert
        Assert.IsType<ArgumentOutOfRangeException>(actual);
        Assert.Same(native, actual);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public async Task Run_ImmutableSnapshot_SupportsIndependentConcurrentOperationOwners()
    {
        // Arrange
        var snapshot = CalendarZonePreparation.Capture(CalendarReferenceOracle.Seasonal());
        var operations = new Task<(long[] Values, long? Remaining)>[8];
        var local = new DateTime(2026, 10, 25, 2, 30, 0);

        // Act
        for (var index = 0; index < operations.Length; index++)
        {
            operations[index] = Task.Run(() =>
            {
                var execution = CalendarReferenceOracle.Scope();
                using var resolver = new CalendarClockResolver(snapshot, execution);
                var candidates = resolver.Resolve(
                    local,
                    new GraphClockResolution(GraphClockGap.Error, GraphClockFold.Both),
                    TestContext.Current.CancellationToken);

                var result = CalendarReferenceOracle.Copy(candidates);
                candidates.Dispose();

                return (result, execution.RetainedRecords);
            });
        }

        var observed = await Task.WhenAll(operations);

        // Assert
        for (var index = 0; index < observed.Length; index++)
        {
            Assert.Equal(
                new[]
                {
                    new DateTime(
                        2026,
                        10,
                        25,
                        0,
                        30,
                        0,
                        DateTimeKind.Utc).Ticks,
                    new DateTime(
                        2026,
                        10,
                        25,
                        1,
                        30,
                        0,
                        DateTimeKind.Utc).Ticks,
                },
                observed[index].Values);

            Assert.Equal(0, observed[index].Remaining);
        }
    }
}
