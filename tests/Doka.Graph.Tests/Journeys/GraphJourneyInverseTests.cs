namespace Doka.Graph.Tests;

public sealed class GraphJourneyInverseTests
{
    [Fact]
    public void Solve_SignedAffineInverse_MatchesEveryLiteralIntegerInSmallFamilies()
    {
        // Arrange
        var cases = new List<InverseCase>();

        for (var denominator = 1; denominator <= 5; denominator++)
        {
            for (var slope = -7; slope <= 5; slope++)
            {
                for (var intercept = -5; intercept <= 14; intercept++)
                {
                    for (var lower = 0; lower <= 8; lower += 2)
                    {
                        cases.Add(new InverseCase(intercept, slope, denominator, lower, lower + 2));
                    }
                }
            }
        }

        var actual = new GraphJourneyTickInterval?[cases.Count];
        var expected = new long[cases.Count][];

        for (var index = 0; index < cases.Count; index++)
        {
            var item = cases[index];
            var ticks = new List<long>();

            for (long departure = 0; departure <= 8; departure++)
            {
                var numerator = (BigInteger)item.Intercept + item.Slope * departure;

                if (numerator.Sign < 0)
                {
                    continue;
                }

                var duration = numerator / item.Denominator;
                duration += numerator % item.Denominator == 0
                    ? 0
                    : 1;

                var arrival = departure + duration;

                if (arrival >= item.Lower
                    && arrival < item.Upper)
                {
                    ticks.Add(departure);
                }
            }

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            expected[index] = ticks.ToArray();
        }

        // Act
        for (var index = 0; index < cases.Count; index++)
        {
            var item = cases[index];
            var contribution = new GraphDurationContribution(
                default,
                new GraphDurationFunction(item.Intercept, item.Slope, item.Denominator),
                0);

            actual[index] = GraphJourneyTickIntervals.Solve(
                new GraphJourneyTickInterval(0, 8),
                in contribution,
                new GraphJourneyTemporalRange(item.Lower, item.Upper));
        }

        // Assert
        for (var index = 0; index < cases.Count; index++)
        {
            var observed = new List<long>();

            if (actual[index] is { } range)
            {
                for (var tick = range.First; tick <= range.Last; tick++)
                {
                    observed.Add(tick);
                }
            }

            Assert.True(
                expected[index]
                    .AsSpan()
                    .SequenceEqual(
                        CollectionsMarshal
                            .AsSpan(observed)),
                $"Inverse mismatch: {cases[index]}; actual={actual[index]}.");
        }
    }

    [Theory]
    [InlineData(-7, 3, -3, -2)]
    [InlineData(-6, 3, -2, -2)]
    [InlineData(7, 3, 2, 3)]
    [InlineData(0, 3, 0, 0)]
    public void Floor_SignedDivision_UsesMathematicalFloorAndCeiling(
        long numerator,
        long denominator,
        long floor,
        long ceiling
    )
    {
        // Arrange
        BigInteger value = numerator;

        // Act
        var actualFloor = GraphJourneyTickIntervals.Floor(value, denominator);
        var actualCeiling = GraphJourneyTickIntervals.Ceiling(value, denominator);

        // Assert
        Assert.Equal(floor, actualFloor);
        Assert.Equal(ceiling, actualCeiling);
    }

    [Fact]
    public void Solve_AcceptedInteriorDeparture_SurvivesTheSingleTickTargetIsland()
    {
        // Arrange
        var contribution = new GraphDurationContribution(default, new GraphDurationFunction(20, 1, 2), 0);

        // Act
        var result = GraphJourneyTickIntervals.Solve(
            new GraphJourneyTickInterval(0, 10),
            in contribution,
            new GraphJourneyTemporalRange(16, 17));

        // Assert
        Assert.Equal(new GraphJourneyTickInterval(4, 4), result);
    }

    [Fact]
    public void Solve_WideArrivalSlope_DoesNotOverflowLongWhenTheAdmittedDepartureIsSmall()
    {
        // Arrange
        var contribution = new GraphDurationContribution(
            default,
            new GraphDurationFunction(0, long.MaxValue - 1, long.MaxValue),
            0);

        // Act
        var result = GraphJourneyTickIntervals.Solve(
            new GraphJourneyTickInterval(0, 2),
            in contribution,
            new GraphJourneyTemporalRange(2, 3));

        // Assert
        Assert.Equal(new GraphJourneyTickInterval(1, 1), result);
    }

    [Fact]
    public void Solve_TrueFiniteK_ExcludesItsEndWhileInfinityDoesNotSupplyAnImplicitDeadline()
    {
        // Arrange
        var maximum = DateTime.MaxValue.Ticks;
        var contribution = new GraphDurationContribution(default, new GraphDurationFunction(1, 0, 1), 0);
        var domain = new GraphJourneyTickInterval(maximum, maximum);

        // Act
        var finite = GraphJourneyTickIntervals.Solve(
            domain,
            in contribution,
            new GraphJourneyTemporalRange(null, (BigInteger)maximum + 1));

        var unbounded = GraphJourneyTickIntervals.Solve(domain, in contribution, default(GraphJourneyTemporalRange));

        // Assert
        Assert.Null(finite);
        Assert.Equal(domain, unbounded);
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 10)]
    public void BestEndpoint_FlexibleFirstFastest_UsesDurationSlopeInsteadOfArrivalSlope(
        bool initialFastest,
        long endpoint
    )
    {
        // Arrange
        var contribution = new GraphDurationContribution(default, new GraphDurationFunction(20, -1, 2), 0);

        // Act
        var actual = GraphJourneyTickIntervals.BestEndpoint(
            new GraphJourneyTickInterval(0, 10),
            in contribution,
            initialFastest);

        // Assert
        Assert.Equal(endpoint, actual);
    }

    [Fact]
    public void Solve_DeadlineThroughoutAndTrueDomain_AreIndependentConjunctiveBounds()
    {
        // Arrange
        var contribution = new GraphDurationContribution(
            new GraphJourneyTemporalRange(2, 9),
            new GraphDurationFunction(3, 0, 1),
            0);

        // Act
        var actual = GraphJourneyTickIntervals.Solve(
            new GraphJourneyTickInterval(0, 10),
            in contribution,
            maximumArrival: 8,
            throughEnd: 7);

        // Assert
        Assert.Equal(new GraphJourneyTickInterval(2, 4), actual);
    }

    private readonly record struct InverseCase(
        long Intercept,
        long Slope,
        long Denominator,
        long Lower,
        long Upper
    );
}
