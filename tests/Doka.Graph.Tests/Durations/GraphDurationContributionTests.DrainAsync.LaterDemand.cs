namespace Doka.Graph.Tests;

public sealed partial class GraphDurationContributionTests
{
    [Fact]
    public async Task DrainAsync_LaterDemand_CannotAdvanceAnEarlierIndependentDemand()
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
    public async Task DrainAsync_SingleTickRawEquality_IsDifferentFromAFunctionEquality(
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
    public async Task DrainAsync_NarrowProof_DoesNotValidateOrCacheTheTrueRowOutsideItsCoverage()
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
    public async Task DrainAsync_OrdinaryProfileAdapter_PreservesOwnedTrueBoundsAndWideValues(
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
        Assert.Equal([3], DurationContributionFixture.Values(result.Rows, 2, 1));
    }
}
