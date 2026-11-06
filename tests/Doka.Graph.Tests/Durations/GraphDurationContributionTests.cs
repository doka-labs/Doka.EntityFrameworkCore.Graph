namespace Doka.Graph.Tests;

public sealed class GraphDurationContributionTests
{
    public static IEnumerable<TheoryDataRow<int, int, int, int, int, int, int>> FiniteCases()
    {
        for (var start = 0; start <= 1; start++)
        {
            for (var width = 1; width <= 3; width++)
            {
                for (var period = 1; period <= 4; period++)
                {
                    for (var count = 1; count <= 3; count++)
                    {
                        for (var slope = 0; slope <= 1; slope++)
                        {
                            foreach (var lastStart in new[] { -1, 2 })
                            {
                                foreach (var hardEnd in new[] { -1, 4 })
                                {
                                    yield return new TheoryDataRow<int, int, int, int, int, int, int>(
                                        start,
                                        width,
                                        period,
                                        count,
                                        slope,
                                        lastStart,
                                        hardEnd);
                                }
                            }
                        }
                    }
                }
            }
        }
    }

    [Theory]
    [MemberData(nameof(FiniteCases))]
    public async Task FiniteGenerationMatchesIndependentRawOccurrenceAndRationalTickEnumeration(
        int start,
        int width,
        int period,
        int count,
        int slope,
        int lastStart,
        int hardEnd
    )
    {
        // Arrange
        var expected = new BigInteger?[12];
        var raw = new BigInteger?[12];
        var conflict = false;

        for (var occurrence = 0; occurrence < count; occurrence++)
        {
            var shift = occurrence * period;

            if (lastStart >= 0
                && start + shift > lastStart)
            {
                continue;
            }

            for (var tick = 0; tick < expected.Length; tick++)
            {
                if (tick < start + shift
                    || tick >= start + width + shift
                    || (hardEnd >= 0 && tick >= hardEnd))
                {
                    continue;
                }

                var numerator = new BigInteger(4 + slope * (tick - shift));
                conflict |= raw[tick] is { } prior && prior != numerator;
                raw[tick] = numerator;
                expected[tick] = (numerator + 1) / 2;
            }
        }

        var template = Template(
            new GraphDurationSection.Affine(
                new GraphTimeWindow(Utc(start), Utc(start + width)),
                TimeSpan.FromTicks(2),
                Utc(0),
                slope,
                2));

        var source = new GraphRecurringDurationSource(
            template,
            Rule(
                start,
                start + width,
                period,
                count,
                lastStart < 0
                    ? null
                    : lastStart,
                hardEnd < 0
                    ? null
                    : hardEnd));

        GraphDurationContribution[]? rows = null;

        // Act
        var error = await Record.ExceptionAsync(async () =>
            rows = (await DurationContributionFixture.DrainAsync(
                source,
                new GraphTickRange(0, 12),
                cancellationToken: TestContext.Current.CancellationToken)).Rows);

        // Assert
        if (conflict)
        {
            Assert.Equal(
                GraphDurationFailureReason.ConflictingSections,
                Assert.IsType<GraphDurationException>(error)
                    .DurationReason);
        }
        else
        {
            Assert.Null(error);
            Assert.Equal(
                expected,
                DurationContributionFixture.Values(
                    Assert.IsType<GraphDurationContribution[]>(rows),
                    0,
                    12));
        }
    }

    [Fact]
    public async Task OperationallyEmptyPrototypeContributesAfterTheSecondShift()
    {
        // Arrange
        var template =
            Template(new GraphDurationSection.Constant(new GraphTimeWindow(null, Utc(0)), TimeSpan.FromTicks(1)));

        var source = new GraphRecurringDurationSource(template, Rule(null, 0, 1, 2));

        // Act
        var result = await DurationContributionFixture.DrainAsync(
            source,
            new GraphTickRange(0, 1),
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new BigInteger?[] { 1 }, DurationContributionFixture.Values(result.Rows, 0, 1));
        Assert.True(result.Coverage.IsComplete);
        Assert.Equal(0, result.Retained);
    }

    [Fact]
    public async Task ShiftedPrototypeConflictCannotBeHiddenByOrdinaryPreparation()
    {
        // Arrange
        var template = Template(
            new GraphDurationSection.Constant(new GraphTimeWindow(null, Utc(0)), TimeSpan.FromTicks(1)),
            new GraphDurationSection.Constant(new GraphTimeWindow(Utc(0), Utc(1)), TimeSpan.FromTicks(2)));

        var source = new GraphRecurringDurationSource(template, Rule(null, 1, 1, 2));

        // Act
        var error = await Record.ExceptionAsync(async () =>
            await DurationContributionFixture.DrainAsync(
                source,
                new GraphTickRange(0, 1),
                cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(
            GraphDurationFailureReason.ConflictingSections,
            Assert.IsType<GraphDurationException>(error)
                .DurationReason);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OnlySurvivingSignedRawDataIsValidated(
        bool masked
    )
    {
        // Arrange
        var template =
            Template(new GraphDurationSection.Constant(new GraphTimeWindow(null, Utc(0)), TimeSpan.FromTicks(-1)));

        var cuts = masked
            ? new JourneyLiteralAvailability([new GraphJourneyTemporalRange(null, null)])
            : null;

        var source = new GraphRecurringDurationSource(template, Rule(null, 0, 1, 2), cuts);
        GraphDurationContribution[]? rows = null;

        // Act
        var error = await Record.ExceptionAsync(async () =>
            rows = (await DurationContributionFixture.DrainAsync(
                source,
                new GraphTickRange(0, 1),
                cancellationToken: TestContext.Current.CancellationToken)).Rows);

        // Assert
        if (masked)
        {
            Assert.Null(error);
            Assert.Empty(Assert.IsType<GraphDurationContribution[]>(rows));
        }
        else
        {
            Assert.Equal(
                GraphDurationFailureReason.NegativeDuration,
                Assert.IsType<GraphDurationException>(error)
                    .DurationReason);
        }
    }

    [Fact]
    public async Task TouchingAvailabilityDoesNotResetOrMergeDifferentAffinePhases()
    {
        // Arrange
        var template = Template(
            new GraphDurationSection.Affine(
                new GraphTimeWindow(Utc(0), Utc(3)),
                TimeSpan.FromTicks(1),
                Utc(0),
                1,
                1));

        var source = new GraphRecurringDurationSource(template, Rule(0, 3, 3, 2));

        // Act
        var result = await DurationContributionFixture.DrainAsync(
            source,
            new GraphTickRange(0, 6),
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(
            new BigInteger?[]
            {
                1,
                2,
                3,
                1,
                2,
                3,
            },
            DurationContributionFixture.Values(result.Rows, 0, 6));

        Assert.Collection(
            result.Rows,
            row => Assert.Equal(BigInteger.Zero, row.OriginShift),
            row => Assert.Equal(new BigInteger(3), row.OriginShift));
    }

    [Theory]
    [InlineData(-1, false)]
    [InlineData(1, false)]
    [InlineData(-1, true)]
    [InlineData(1, true)]
    public async Task InfiniteSelectedPrefixRequiresAnAnalyticSurvivingProof(
        int slope,
        bool masked
    )
    {
        // Arrange
        var template = Template(
            new GraphDurationSection.Affine(
                new GraphTimeWindow(null, Utc(0)),
                TimeSpan.FromTicks(10),
                Utc(0),
                slope,
                1));

        var source = new GraphRecurringDurationSource(
            template,
            Rule(null, 0, 1),
            masked
                ? new JourneyLiteralAvailability([new GraphJourneyTemporalRange(null, null)])
                : null);

        // Act
        var error = await Record.ExceptionAsync(async () =>
            await DurationContributionFixture.DrainAsync(
                source,
                new GraphTickRange(0, 2),
                cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        if (masked)
        {
            Assert.Null(error);
        }
        else
        {
            Assert.Equal(
                slope > 0
                    ? GraphDurationFailureReason.NegativeDuration
                    : GraphDurationFailureReason.ConflictingSections,
                Assert.IsType<GraphDurationException>(error)
                    .DurationReason);
        }
    }

    [Fact]
    public async Task InfiniteIdenticalConstantsCloseWithoutInventingGlobalExhaustion()
    {
        // Arrange
        var source = new GraphRecurringDurationSource(
            Template(new GraphDurationSection.Constant(new GraphTimeWindow(null, Utc(0)), TimeSpan.FromTicks(7))),
            Rule(null, 0, 1));

        // Act
        var result = await DurationContributionFixture.DrainAsync(
            source,
            new GraphTickRange(0, 3),
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        var row = Assert.Single(result.Rows);
        Assert.True(row.Domain.IsUnbounded);
        Assert.True(result.Coverage.IsComplete);
        Assert.False(result.Coverage.IsSourceExhausted);
        Assert.Equal(new BigInteger?[] { 7, 7, 7 }, DurationContributionFixture.Values(result.Rows, 0, 3));
    }

    [Fact]
    public async Task GeneratedFiniteKDoesNotBecomePositiveInfinity()
    {
        // Arrange
        var maximum = DateTime.MaxValue.Ticks;
        var template = Template(
            new GraphDurationSection.Constant(
                new GraphTimeWindow(Utc(maximum - 1), Utc(maximum)),
                TimeSpan.Zero));

        var source = new GraphRecurringDurationSource(template, Rule(maximum - 1, maximum, 1, 2));

        // Act
        var result = await DurationContributionFixture.DrainAsync(
            source,
            new GraphTickRange(maximum, maximum + 1),
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(
            new BigInteger(maximum + 1),
            Assert.Single(result.Rows)
                .Domain.EndExclusive);

        Assert.False(result.Coverage.IsSourceExhausted);
    }

    [Fact]
    public async Task QueryAndExceptionFragmentsKeepThePrototypeOrigin()
    {
        // Arrange
        var source = new GraphRecurringDurationSource(
            Template(
                new GraphDurationSection.Affine(
                    new GraphTimeWindow(Utc(0), Utc(10)),
                    TimeSpan.FromTicks(10),
                    Utc(0),
                    1,
                    2)),
            Rule(0, 10, 20, 1),
            new JourneyLiteralAvailability([new GraphJourneyTemporalRange(4, 6)]));

        // Act
        var result = await DurationContributionFixture.DrainAsync(
            source,
            new GraphTickRange(2, 8),
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(
            new BigInteger?[]
            {
                11,
                12,
                null,
                null,
                13,
                14,
            },
            DurationContributionFixture.Values(result.Rows, 2, 6));

        Assert.All(result.Rows, row => Assert.Equal(BigInteger.Zero, row.OriginShift));
        Assert.Equal(new BigInteger(0), result.Rows[0].Domain.StartInclusive);
        Assert.Equal(new BigInteger(10), result.Rows[1].Domain.EndExclusive);
    }

    [Fact]
    public async Task ArbitraryRawCutOrderIsUnitedBeforeEitherProducerUsesIt()
    {
        // Arrange
        var cuts = new JourneyLiteralAvailability(
        [
            new GraphJourneyTemporalRange(7, 9), new GraphJourneyTemporalRange(2, 4),
            new GraphJourneyTemporalRange(3, 7),
        ]);

        var rule = Rule(0, 10, 20, 1);
        var source = new GraphRecurringDurationSource(
            Template(new GraphDurationSection.Constant(new GraphTimeWindow(Utc(0), Utc(10)), TimeSpan.FromTicks(2))),
            rule,
            cuts);

        // Act
        var result = await DurationContributionFixture.DrainAsync(
            source,
            new GraphTickRange(0, 10),
            cancellationToken: TestContext.Current.CancellationToken);

        var availability = await DurationContributionFixture.WindowsAsync(
            new GraphRecurrenceAvailabilitySource(rule, cuts),
            new GraphTickRange(0, 10),
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(
            new BigInteger?[]
            {
                2,
                2,
                null,
                null,
                null,
                null,
                null,
                null,
                null,
                2,
            },
            DurationContributionFixture.Values(result.Rows, 0, 10));

        Assert.Equal(new GraphJourneyTemporalRange[] { new(0, 2), new(9, 10) }, availability);
    }

    [Fact]
    public async Task CountStartAndHardEndDoNotRefillRemovedOccurrences()
    {
        // Arrange
        var source = new GraphRecurringDurationSource(
            Template(new GraphDurationSection.Constant(new GraphTimeWindow(Utc(0), Utc(2)), TimeSpan.FromTicks(1))),
            Rule(0, 2, 4, 2, 4, 5),
            new JourneyLiteralAvailability([new GraphJourneyTemporalRange(0, 2)]));

        // Act
        var result = await DurationContributionFixture.DrainAsync(
            source,
            new GraphTickRange(0, 12),
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(
            new GraphJourneyTemporalRange(4, 5),
            Assert.Single(result.Rows)
                .Domain);
    }

    [Fact]
    public async Task LaterDemandCannotAdvanceAnEarlierIndependentDemand()
    {
        // Arrange
        var source = new GraphRecurringDurationSource(
            Template(new GraphDurationSection.Constant(new GraphTimeWindow(Utc(0), Utc(1)), TimeSpan.FromTicks(1))),
            Rule(0, 1, 100, 2));

        // Act
        var later = await DurationContributionFixture.DrainAsync(
            source,
            new GraphTickRange(100, 101),
            cancellationToken: TestContext.Current.CancellationToken);

        var earlier = await DurationContributionFixture.DrainAsync(
            source,
            new GraphTickRange(0, 1),
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(
            new GraphJourneyTemporalRange(100, 101),
            Assert.Single(later.Rows)
                .Domain);

        Assert.Equal(
            new GraphJourneyTemporalRange(0, 1),
            Assert.Single(earlier.Rows)
                .Domain);

        Assert.Equal(0, later.Retained);
        Assert.Equal(0, earlier.Retained);
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    public async Task SingleTickRawEqualityIsDifferentFromAFunctionEquality(
        int width,
        bool conflict
    )
    {
        // Arrange
        var source = new GraphRecurringDurationSource(
            Template(
                new GraphDurationSection.Constant(new GraphTimeWindow(Utc(0), Utc(width)), TimeSpan.FromTicks(1)),
                new GraphDurationSection.Affine(
                    new GraphTimeWindow(Utc(0), Utc(width)),
                    TimeSpan.FromTicks(1),
                    Utc(0),
                    1,
                    1)),
            Rule(0, width, 3, 1));

        // Act
        var error = await Record.ExceptionAsync(async () =>
            await DurationContributionFixture.DrainAsync(
                source,
                new GraphTickRange(0, width),
                cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        if (conflict)
        {
            Assert.Equal(
                GraphDurationFailureReason.ConflictingSections,
                Assert.IsType<GraphDurationException>(error)
                    .DurationReason);
        }
        else
        {
            Assert.Null(error);
        }
    }

    [Fact]
    public async Task NarrowProofDoesNotValidateOrCacheTheTrueRowOutsideItsCoverage()
    {
        // Arrange
        var source = new GraphRecurringDurationSource(
            Template(
                new GraphDurationSection.Constant(new GraphTimeWindow(Utc(0), Utc(2)), TimeSpan.FromTicks(1)),
                new GraphDurationSection.Affine(
                    new GraphTimeWindow(Utc(0), Utc(2)),
                    TimeSpan.FromTicks(1),
                    Utc(0),
                    1,
                    1)),
            Rule(0, 2, 3, 1));

        // Act
        var narrow = await DurationContributionFixture.DrainAsync(
            source,
            new GraphTickRange(0, 1),
            cancellationToken: TestContext.Current.CancellationToken);

        var widerError = await Record.ExceptionAsync(async () =>
            await DurationContributionFixture.DrainAsync(
                source,
                new GraphTickRange(0, 2),
                cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(
            new GraphJourneyTemporalRange(0, 2),
            Assert.Single(narrow.Rows)
                .Domain);

        Assert.Equal(new GraphTickRange(0, 1), narrow.Coverage.Requested);
        Assert.Equal(1, narrow.Coverage.ProvenUntilExclusive);
        Assert.True(narrow.Coverage.IsComplete);
        Assert.False(narrow.Coverage.IsSourceExhausted);
        Assert.Equal(
            GraphDurationFailureReason.ConflictingSections,
            Assert.IsType<GraphDurationException>(widerError)
                .DurationReason);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OrdinaryProfileAdapterPreservesOwnedTrueBoundsAndWideValues(
        bool unbounded
    )
    {
        // Arrange
        var profile = GraphDurationProfile.Create(
        [
            new GraphDurationSection.Constant(
                unbounded
                    ? default
                    : new GraphTimeWindow(Utc(2), Utc(5)),
                TimeSpan.FromTicks(3)),
        ]);

        var source = new GraphDurationProfileSource(profile);

        // Act
        var result = await DurationContributionFixture.DrainAsync(
            source,
            new GraphTickRange(2, 3),
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        var row = Assert.Single(result.Rows);
        Assert.Equal(
            unbounded
                ? new GraphJourneyTemporalRange(null, null)
                : new GraphJourneyTemporalRange(2, 5),
            row.Domain);

        Assert.Equal(BigInteger.Zero, row.OriginShift);
        Assert.Equal(new BigInteger?[] { 3 }, DurationContributionFixture.Values(result.Rows, 2, 1));
    }

    [Fact]
    public void WideArithmeticDoesNotBorrowScalarOverflowBounds()
    {
        // Arrange
        var shift = (BigInteger)Int128.MaxValue * 100;
        var function = new GraphDurationFunction(1, -2, 3);

        // Act
        var actual = GraphDurationArithmetic.EvaluateTicks(in function, BigInteger.Zero, shift);

        // Assert
        Assert.Equal((1 + 2 * shift + 2) / 3, actual);
    }

    internal static DateTime Utc(
        long value
    ) => new(value, DateTimeKind.Utc);

    internal static PreparedGraphRecurrence Rule(
        long? start,
        long? end,
        long period,
        long? count = null,
        long? lastStart = null,
        long? hardEnd = null
    )
        => GraphRecurrencePreparation.Prepare(
            GraphRecurrenceTestFixtures.Rule(
                start,
                end,
                period,
                count,
                lastStart,
                hardEnd));

    internal static GraphRecurringDurationTemplate Template(
        params GraphDurationSection[] sections
    )
        => GraphRecurringDurationTemplate.Create(sections, Utc(0));
}

/// <summary>Collects handed-off rows as host output; expected duration values remain literal in each test.</summary>
internal static class DurationContributionFixture
{
    internal static async Task<(
        GraphDurationContribution[] Rows,
        GraphJourneyTemporalCoverage Coverage,
        long? Retained
        )> DrainAsync(
        IGraphDurationContributionSource source,
        GraphTickRange demand,
        CancellationToken cancellationToken
    )
    {
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 4096 },
            timeProvider: default,
            observations: default,
            cancellationToken: cancellationToken);

        execution.Retain(1);
        IGraphDurationContributionCursor? cursor = null;
        var rows = new List<GraphDurationContribution>();

        Exception? failure = null;

        try
        {
            cursor = await source.OpenAsync(demand, execution, cancellationToken);

            while (await cursor.ReadAsync(1, cancellationToken) is { } batch)
            {
                using (batch)
                {
                    for (var index = 0; index < batch.Count; index++)
                    {
                        rows.Add(batch[index]);
                    }
                }
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await GraphReadCleanup.CaptureAsync(cursor, failure);
        failure = GraphReadCleanup.Release(execution, 1, failure);
        GraphReadCleanup.Throw(failure);

        return (rows.ToArray(), cursor!.Coverage, execution.RetainedRecords);
    }

    internal static BigInteger?[] Values(
        GraphDurationContribution[] rows,
        long start,
        int count
    )
    {
        var values = new BigInteger?[count];

        for (var offset = 0; offset < count; offset++)
        {
            foreach (var row in rows)
            {
                if (row.Domain.Contains(start + offset))
                {
                    var value = GraphDurationArithmetic.EvaluateTicks(row.Function, start + offset, row.OriginShift);
                    Assert.True(values[offset] is null || values[offset] == value);
                    values[offset] = value;
                }
            }
        }

        return values;
    }

    internal static async Task<GraphJourneyTemporalRange[]> WindowsAsync(
        IGraphJourneyAvailabilitySource source,
        GraphTickRange demand,
        CancellationToken cancellationToken
    )
    {
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 4096 },
            timeProvider: default,
            observations: default,
            cancellationToken: cancellationToken);

        execution.Retain(1);
        var cursor = await source.OpenAsync(demand, execution, cancellationToken);
        var rows = new List<GraphJourneyTemporalRange>();

        try
        {
            while (await cursor.ReadAsync(1, cancellationToken) is { } batch)
            {
                using (batch)
                {
                    for (var index = 0; index < batch.Count; index++)
                    {
                        rows.Add(batch[index]);
                    }
                }
            }
        }
        finally
        {
            await cursor.DisposeAsync();
            execution.Release(1);
        }

        Assert.Equal(0, execution.RetainedRecords);

        return rows.ToArray();
    }
}
