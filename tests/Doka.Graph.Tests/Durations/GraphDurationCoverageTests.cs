namespace Doka.Graph.Tests;

/// <summary>Checks coverage against explicit tick membership and meaningful infinite boundaries.</summary>
public sealed class GraphDurationCoverageTests
{
    /// <summary>Provides independently represented available and defined tick sets.</summary>
    public static TheoryData<int, int> CoverageCases { get; } = CreateCoverageCases();

    [Theory]
    [MemberData(nameof(CoverageCases))]
    public void RequireCoverage_EveryAvailableTick_MustBeDefinedWithoutRequiringUnavailableTicks(
        int available,
        int defined
    )
    {
        // Arrange
        var profile = GraphDurationProfile.Create(GraphDurationTestFixtures.ProfileSections(defined, 5));
        var availability = GraphDurationTestFixtures.Availability(available, 5);
        var expected = (available & ~defined) == 0;
        GraphDurationProfile? actual = null;

        // Act
        var error = Record.Exception(() => actual = profile.RequireCoverage(availability));

        // Assert
        if (expected)
        {
            Assert.Null(error);
            Assert.Same(profile, actual);
        }
        else
        {
            var failure = Assert.IsType<GraphDurationException>(error);
            Assert.Equal(GraphDurationFailureReason.MissingDuration, failure.DurationReason);
            Assert.Null(actual);
        }
    }

    [Fact]
    public void RequireCoverage_EmptyProfileAnd_EmptyAvailabilityHaveNoMissingDuration()
    {
        // Arrange
        var profile = GraphDurationProfile.Empty;

        // Act
        var actual = profile.RequireCoverage(GraphWindowSet.Empty);

        // Assert
        Assert.Same(profile, actual);
        Assert.True(profile.IsFifo);
    }

    [Fact]
    public void RequireCoverage_AFormalAvailabilityRangeBeforeMinValue_InventsNoRepresentableTick()
    {
        // Arrange
        var profile = GraphDurationProfile.Empty;
        var availability = GraphWindowSet.Create([new GraphTimeWindow(null, GraphDurationTestFixtures.Utc(0))]);

        // Act
        var actual = profile.RequireCoverage(availability);

        // Assert
        Assert.Same(profile, actual);
        Assert.Equal(1, availability.Count);
    }

    [Fact]
    public void RequireCoverage_MaxValue_IsARealDepartureWithAFiniteExcludedMPlusOneBoundary()
    {
        // Arrange
        var maximum = DateTime.SpecifyKind(DateTime.MaxValue, DateTimeKind.Utc);
        var domain = new GraphTimeWindow(maximum, null);
        var profile = GraphDurationProfile.Create([new GraphDurationSection.Constant(domain, TimeSpan.Zero)]);
        var availability = GraphWindowSet.Create([domain]);

        // Act
        var actual = profile.RequireCoverage(availability);
        var duration = actual.GetDuration(maximum);

        // Assert
        Assert.Same(profile, actual);
        Assert.Equal(TimeSpan.Zero, duration);
        Assert.Null(
            profile.GetWindow(0)
                .End);
    }

    [Fact]
    public void RequireCoverage_AFinite_EndAtMaxValueDoesNotCoverTheMaxValueTick()
    {
        // Arrange
        var maximum = DateTime.SpecifyKind(DateTime.MaxValue, DateTimeKind.Utc);
        var profile = GraphDurationProfile.Create(
            [GraphDurationTestFixtures.Constant(maximum.Ticks - 1, maximum.Ticks, 0)]);

        var availability = GraphWindowSet.Create([new GraphTimeWindow(maximum, null)]);

        // Act
        var error = Record.Exception(() => profile.RequireCoverage(availability));

        // Assert
        var failure = Assert.IsType<GraphDurationException>(error);
        Assert.Equal(GraphDurationFailureReason.MissingDuration, failure.DurationReason);
        Assert.Equal(
            maximum,
            profile.GetWindow(0)
                .End);
    }

    [Fact]
    public void Create_TouchingEquivalentDomains_MergeWithoutLosingTheUnboundedEnd()
    {
        // Arrange
        var maximum = DateTime.SpecifyKind(DateTime.MaxValue, DateTimeKind.Utc);
        GraphDurationSection[] input =
        [
            GraphDurationTestFixtures.Constant(maximum.Ticks - 1, maximum.Ticks, 0),
            new GraphDurationSection.Constant(new GraphTimeWindow(maximum, null), TimeSpan.Zero),
        ];

        // Act
        var profile = GraphDurationProfile.Create(input);

        // Assert
        Assert.Equal(1, profile.Count);
        Assert.Equal(
            GraphDurationTestFixtures.Utc(maximum.Ticks - 1),
            profile.GetWindow(0)
                .Start);

        Assert.Null(
            profile.GetWindow(0)
                .End);

        Assert.Equal(TimeSpan.Zero, profile.GetDuration(maximum));
    }

    [Fact]
    public void RequireCoverage_CanonicalAvailabilityGaps_DoNotRequireAnArtificialDuration()
    {
        // Arrange
        var profile = GraphDurationProfile.Create(
        [
            GraphDurationTestFixtures.Constant(0, 2, 1),
            GraphDurationTestFixtures.Constant(4, 6, 2),
        ]);

        var availability = GraphWindowSet.Create(
            [GraphDurationTestFixtures.Window(1, 2), GraphDurationTestFixtures.Window(4, 5)]);

        // Act
        var actual = profile.RequireCoverage(availability);

        // Assert
        Assert.Same(profile, actual);
    }

    [Fact]
    public void RequireCoverage_DifferentTouchingDurationFunctions_JointlyCoverOneAvailabilityWindow()
    {
        // Arrange
        var profile = GraphDurationProfile.Create(
        [
            GraphDurationTestFixtures.Constant(0, 2, 1),
            GraphDurationTestFixtures.Constant(2, 4, 2),
        ]);

        var availability = GraphWindowSet.Create([GraphDurationTestFixtures.Window(0, 4)]);

        // Act
        var actual = profile.RequireCoverage(availability);

        // Assert
        Assert.Same(profile, actual);
        Assert.Equal(2, profile.Count);
    }

    [Fact]
    public void RequireCoverage_FineAvailableTicks_AreNotReducedToTheStoredPrecision()
    {
        // Arrange
        var profile = GraphDurationProfile.Create(
            [GraphDurationTestFixtures.Constant(0, 20, 1)],
            GraphTimePolicy.Microseconds);

        var availability = GraphWindowSet.Create([GraphDurationTestFixtures.Window(19, 20)]);

        // Act
        var actual = profile.RequireCoverage(availability);

        // Assert
        Assert.Same(profile, actual);
        Assert.Equal(TimeSpan.FromTicks(1), actual.GetDuration(GraphDurationTestFixtures.Utc(19)));
    }

    [Fact]
    public void RequireCoverage_NullAvailability_RemainsAnArgumentError()
    {
        // Arrange
        var profile = GraphDurationProfile.Empty;

        // Act
        var error = Record.Exception(() => profile.RequireCoverage(null!));

        // Assert
        Assert.IsType<ArgumentNullException>(error);
    }

    private static TheoryData<int, int> CreateCoverageCases()
    {
        var cases = new TheoryData<int, int>();

        for (var available = 0; available < 32; available++)
        {
            for (var defined = 0; defined < 32; defined++)
            {
                cases.Add(available, defined);
            }
        }

        return cases;
    }
}
