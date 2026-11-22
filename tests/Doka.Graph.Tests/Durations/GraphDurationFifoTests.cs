namespace Doka.Graph.Tests;

/// <summary>Compares exact FIFO qualification with independently enumerated effective arrivals.</summary>
public sealed class GraphDurationFifoTests
{
    /// <summary>Provides nonnegative finite affine domains; expected FIFO comes from tick enumeration.</summary>
    public static TheoryData<long, long, long, int> ProfileCases { get; } = CreateProfileCases();

    [Theory]
    [MemberData(nameof(ProfileCases))]
    public void Create_GeneralProfileClassification_MatchesEveryDefinedTickArrival(
        long basis,
        long change,
        long elapsed,
        int length
    )
    {
        // Arrange
        GraphDurationSection[] input = [GraphDurationTestFixtures.Affine(0, length, basis, 0, change, elapsed)];
        var expected = EnumerateFifo(basis, change, elapsed, length);

        // Act
        var profile = GraphDurationProfile.Create(input);

        // Assert
        Assert.Equal(expected, profile.IsFifo);
    }

    [Theory]
    [MemberData(nameof(ProfileCases))]
    public void Create_ExplicitFifoCreation_RejectsExactlyTheEnumeratedNonFifoProfiles(
        long basis,
        long change,
        long elapsed,
        int length
    )
    {
        // Arrange
        GraphDurationSection[] input = [GraphDurationTestFixtures.Affine(0, length, basis, 0, change, elapsed)];
        var expected = EnumerateFifo(basis, change, elapsed, length);
        GraphDurationProfile? actual = null;

        // Act
        var error = Record.Exception(() => actual = GraphDurationProfile.Create(input, requireFifo: true));

        // Assert
        if (expected)
        {
            Assert.Null(error);
            Assert.NotNull(actual);
            Assert.True(actual.IsFifo);
        }
        else
        {
            var failure = Assert.IsType<GraphDurationException>(error);
            Assert.Equal(GraphDurationFailureReason.NonFifo, failure.DurationReason);
            Assert.Null(actual);
        }
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(3, false)]
    public void Create_ADecreasingRawArrival_CanRemainConstantOnlyAfterTickCeiling(
        int length,
        bool expected
    )
    {
        // Arrange
        GraphDurationSection[] input = [GraphDurationTestFixtures.Affine(0, length, 3, 0, -3, 2)];

        // Act
        var profile = GraphDurationProfile.Create(input);

        // Assert
        Assert.Equal(expected, profile.IsFifo);
        Assert.Equal(TimeSpan.FromTicks(2), profile.GetDuration(GraphDurationTestFixtures.Utc(1)));
    }

    [Fact]
    public void GraphDurationFifo_ADefinedGap_DoesNotHideAnArrivalInversionBetweenItsSides()
    {
        // Arrange
        var profile = GraphDurationProfile.Create(
        [
            GraphDurationTestFixtures.Constant(0, 1, 100),
            GraphDurationTestFixtures.Constant(10, 11, 1),
        ]);

        // Act
        var error = Record.Exception(profile.RequireFifo);

        // Assert
        Assert.False(profile.IsFifo);
        var failure = Assert.IsType<GraphDurationException>(error);
        Assert.Equal(GraphDurationFailureReason.NonFifo, failure.DurationReason);
    }

    [Fact]
    public void Create_FifoArrivalSlope_IsWidenedBeforeAddingLargeCoprimeCoefficients()
    {
        // Arrange
        GraphDurationSection[] input =
            [GraphDurationTestFixtures.Affine(0, 2, 0, 0, long.MaxValue, long.MaxValue - 1)];

        // Act
        var profile = GraphDurationProfile.Create(input, requireFifo: true);

        // Assert
        Assert.True(profile.IsFifo);
        Assert.Equal(TimeSpan.FromTicks(2), profile.GetDuration(GraphDurationTestFixtures.Utc(1)));
    }

    [Fact]
    public void Create_Half_OpenSectionBoundariesCompareTheirLastAndFirstDefinedTicks()
    {
        // Arrange
        GraphDurationSection[] input =
        [
            GraphDurationTestFixtures.Constant(0, 2, 2),
            GraphDurationTestFixtures.Constant(2, 4, 0),
        ];

        // Act
        var profile = GraphDurationProfile.Create(input);

        // Assert
        Assert.False(profile.IsFifo);
    }

    [Fact]
    public void GraphDurationFifo_FifoQualification_ChecksTheLastBoundaryAfterAnEarlierBoundaryPasses()
    {
        // Arrange
        var profile = GraphDurationProfile.Create(
        [
            GraphDurationTestFixtures.Constant(0, 1, 1),
            GraphDurationTestFixtures.Constant(2, 3, 10),
            GraphDurationTestFixtures.Constant(4, 5, 0),
        ]);

        // Act
        var error = Record.Exception(profile.RequireFifo);

        // Assert
        Assert.False(profile.IsFifo);
        var failure = Assert.IsType<GraphDurationException>(error);
        Assert.Equal(GraphDurationFailureReason.NonFifo, failure.DurationReason);
    }

    [Fact]
    public void Create_EqualWideArrivalsAtMaxValue_AreNotClampedBeforeFifoComparison()
    {
        // Arrange
        var maximum = DateTime.MaxValue.Ticks;
        GraphDurationSection[] input =
        [
            GraphDurationTestFixtures.Constant(maximum - 1, maximum, 2),
            new GraphDurationSection.Constant(
                new GraphTimeWindow(GraphDurationTestFixtures.Utc(maximum), null),
                TimeSpan.FromTicks(1)),
        ];

        // Act
        var profile = GraphDurationProfile.Create(input, requireFifo: true);

        // Assert
        Assert.True(profile.IsFifo);
        Assert.Same(profile, profile.RequireFifo());
    }

    [Fact]
    public void Create_ConstantUnboundedProfile_ProvesFifoWithoutEnumeratingItsAxis()
    {
        // Arrange
        GraphDurationSection[] input =
        [
            new GraphDurationSection.Constant(
                new GraphTimeWindow(null, null),
                TimeSpan.MaxValue),
        ];

        // Act
        var profile = GraphDurationProfile.Create(input, requireFifo: true);

        // Assert
        Assert.True(profile.IsFifo);
        Assert.Equal(TimeSpan.MaxValue, profile.GetDuration(GraphDurationTestFixtures.Utc(DateTime.MaxValue.Ticks)));
    }

    private static bool EnumerateFifo(
        long basis,
        long change,
        long elapsed,
        int length
    )
    {
        BigInteger? previous = null;

        for (var tick = 0; tick < length; tick++)
        {
            var raw = GraphDurationTestFixtures.Numerator(basis, 0, change, elapsed, tick);
            var arrival = tick + GraphDurationTestFixtures.Ceiling(raw, elapsed);

            if (previous is { } earlier
                && arrival < earlier)
            {
                return false;
            }

            previous = arrival;
        }

        return true;
    }

    private static TheoryData<long, long, long, int> CreateProfileCases()
    {
        var cases = new TheoryData<long, long, long, int>();

        for (var basis = 0; basis <= 6; basis++)
        {
            for (var change = -6; change <= 6; change++)
            {
                for (var elapsed = 1; elapsed <= 5; elapsed++)
                {
                    for (var length = 1; length <= 6; length++)
                    {
                        var nonnegative = true;

                        for (var tick = 0; tick < length; tick++)
                        {
                            if (GraphDurationTestFixtures.Numerator(basis, 0, change, elapsed, tick)
                                    .Sign
                                < 0)
                            {
                                nonnegative = false;

                                break;
                            }
                        }

                        if (nonnegative)
                        {
                            cases.Add(basis, change, elapsed, length);
                        }
                    }
                }
            }
        }

        return cases;
    }
}
