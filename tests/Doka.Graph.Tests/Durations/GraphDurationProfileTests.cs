namespace Doka.Graph.Tests;

/// <summary>Verifies raw-domain validation, exact conflict semantics and immutable prepared normal forms.</summary>
public sealed class GraphDurationProfileTests
{
    [Fact]
    public void EquivalentOverlappingAndTouchingConstantsBecomeOneOwnedSection()
    {
        // Arrange
        GraphDurationSection[] input =
        [
            GraphDurationTestFixtures.Constant(4, 8, 2),
            GraphDurationTestFixtures.Constant(0, 5, 2),
            GraphDurationTestFixtures.Constant(1, 3, 2),
        ];

        // Act
        var profile = GraphDurationProfile.Create(input);

        // Assert
        Assert.Equal(1, profile.Count);
        Assert.Equal(GraphDurationTestFixtures.Window(0, 8), profile.GetWindow(0));
        Assert.Equal(TimeSpan.FromTicks(2), profile.GetDuration(GraphDurationTestFixtures.Utc(7)));
    }

    [Fact]
    public void DifferentOriginsAndReducedRatesCanDescribeOneRawFunction()
    {
        // Arrange
        GraphDurationSection[] input =
        [
            GraphDurationTestFixtures.Affine(2, 6, 2, 2, 2, 4),
            GraphDurationTestFixtures.Affine(0, 4, 1, 0, 1, 2),
        ];

        // Act
        var profile = GraphDurationProfile.Create(input);

        // Assert
        Assert.Equal(1, profile.Count);
        Assert.Equal(GraphDurationTestFixtures.Window(0, 6), profile.GetWindow(0));
        Assert.Equal(TimeSpan.FromTicks(3), profile.GetDuration(GraphDurationTestFixtures.Utc(3)));
    }

    [Fact]
    public void DifferentTouchingFunctionsRetainTheRightBoundaryOwner()
    {
        // Arrange
        GraphDurationSection[] input =
        [
            GraphDurationTestFixtures.Constant(0, 2, 5),
            GraphDurationTestFixtures.Constant(2, 4, 1),
        ];

        // Act
        var profile = GraphDurationProfile.Create(input);

        // Assert
        Assert.Equal(2, profile.Count);
        Assert.Equal(TimeSpan.FromTicks(5), profile.GetDuration(GraphDurationTestFixtures.Utc(1)));
        Assert.Equal(TimeSpan.FromTicks(1), profile.GetDuration(GraphDurationTestFixtures.Utc(2)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExactAgreementOnOneSharedTickPreservesEachFunctionElsewhere(
        bool unboundedStart
    )
    {
        // Arrange
        GraphDurationSection[] input =
        [
            new GraphDurationSection.Constant(
                new GraphTimeWindow(
                    unboundedStart
                        ? null
                        : GraphDurationTestFixtures.Utc(0),
                    GraphDurationTestFixtures.Utc(2)),
                TimeSpan.FromTicks(1)),
            GraphDurationTestFixtures.Affine(1, 3, 1, 1, 1, 1),
        ];

        // Act
        var profile = GraphDurationProfile.Create(input);

        // Assert
        Assert.Equal(2, profile.Count);
        Assert.Equal(
            new GraphTimeWindow(
                unboundedStart
                    ? null
                    : GraphDurationTestFixtures.Utc(0),
                GraphDurationTestFixtures.Utc(1)),
            profile.GetWindow(0));

        Assert.Equal(TimeSpan.FromTicks(1), profile.GetDuration(GraphDurationTestFixtures.Utc(0)));
        Assert.Equal(TimeSpan.FromTicks(1), profile.GetDuration(GraphDurationTestFixtures.Utc(1)));
        Assert.Equal(TimeSpan.FromTicks(2), profile.GetDuration(GraphDurationTestFixtures.Utc(2)));
    }

    [Fact]
    public void EquivalentMergePreservesNegativeInfinityInsteadOfInventingAFiniteMinimum()
    {
        // Arrange
        GraphDurationSection[] input =
        [
            new GraphDurationSection.Constant(
                new GraphTimeWindow(null, GraphDurationTestFixtures.Utc(4)),
                TimeSpan.FromTicks(1)),
            GraphDurationTestFixtures.Constant(0, 8, 1),
        ];

        // Act
        var profile = GraphDurationProfile.Create(input);

        // Assert
        Assert.Equal(1, profile.Count);
        Assert.Null(
            profile.GetWindow(0)
                .Start);

        Assert.Equal(
            GraphDurationTestFixtures.Utc(8),
            profile.GetWindow(0)
                .End);
    }

    [Fact]
    public void OneTickNestedAgreementAddsNoConflictingOperationalValue()
    {
        // Arrange
        GraphDurationSection[] input =
        [
            GraphDurationTestFixtures.Constant(0, 4, 1),
            GraphDurationTestFixtures.Affine(1, 2, 1, 1, 2, 1),
        ];

        // Act
        var profile = GraphDurationProfile.Create(input);

        // Assert
        Assert.Equal(1, profile.Count);
        Assert.Equal(TimeSpan.FromTicks(1), profile.GetDuration(GraphDurationTestFixtures.Utc(3)));
    }

    [Fact]
    public void DifferentDenominatorsCanPrescribeTheSameExactFractionOnTheirOnlySharedTick()
    {
        // Arrange
        GraphDurationSection[] input =
        [
            GraphDurationTestFixtures.Affine(0, 2, 0, 0, 1, 2),
            GraphDurationTestFixtures.Affine(1, 3, 1, 3, 1, 4),
        ];

        // Act
        var profile = GraphDurationProfile.Create(input);

        // Assert
        Assert.Equal(2, profile.Count);
        Assert.Equal(GraphDurationTestFixtures.Window(0, 1), profile.GetWindow(0));
        Assert.Equal(GraphDurationTestFixtures.Window(1, 3), profile.GetWindow(1));
        Assert.Equal(TimeSpan.Zero, profile.GetDuration(GraphDurationTestFixtures.Utc(0)));
        Assert.Equal(TimeSpan.FromTicks(1), profile.GetDuration(GraphDurationTestFixtures.Utc(1)));
        Assert.Equal(TimeSpan.FromTicks(1), profile.GetDuration(GraphDurationTestFixtures.Utc(2)));
    }

    [Fact]
    public void EqualCeilingDoesNotRepairDifferentRawValuesOnOneTick()
    {
        // Arrange
        GraphDurationSection[] input =
        [
            GraphDurationTestFixtures.Affine(0, 1, 1, 1, 1, 2),
            GraphDurationTestFixtures.Affine(0, 1, 1, 1, 1, 3),
        ];

        // Act
        var error = Record.Exception(() => GraphDurationProfile.Create(input));

        // Assert
        var failure = Assert.IsType<GraphDurationException>(error);
        Assert.Equal(GraphDurationFailureReason.ConflictingSections, failure.DurationReason);
    }

    [Fact]
    public void ASharedCrossingPointDoesNotRepairAMultiTickConflict()
    {
        // Arrange
        GraphDurationSection[] input =
        [
            GraphDurationTestFixtures.Constant(0, 3, 1),
            GraphDurationTestFixtures.Affine(0, 3, 1, 1, 1, 1),
        ];

        // Act
        var error = Record.Exception(() => GraphDurationProfile.Create(input));

        // Assert
        var failure = Assert.IsType<GraphDurationException>(error);
        Assert.Equal(GraphDurationFailureReason.ConflictingSections, failure.DurationReason);
    }

    [Fact]
    public void PreparationDoesNotRetainTheCallersMutableSectionArray()
    {
        // Arrange
        GraphDurationSection[] input = [GraphDurationTestFixtures.Constant(0, 2, 1)];
        var profile = GraphDurationProfile.Create(input);

        // Act
        input[0] = GraphDurationTestFixtures.Constant(0, 2, 99);

        // Assert
        Assert.Equal(TimeSpan.FromTicks(1), profile.GetDuration(GraphDurationTestFixtures.Utc(1)));
        Assert.Equal(GraphDurationTestFixtures.Window(0, 2), profile.GetWindow(0));
    }

    [Fact]
    public void NegativeReferenceOutsideTheDomainDoesNotRejectANonnegativeFunction()
    {
        // Arrange
        GraphDurationSection[] input = [GraphDurationTestFixtures.Affine(2, 4, -1, 0, 1, 1)];

        // Act
        var profile = GraphDurationProfile.Create(input);

        // Assert
        Assert.Equal(TimeSpan.FromTicks(1), profile.GetDuration(GraphDurationTestFixtures.Utc(2)));
        Assert.Equal(TimeSpan.FromTicks(2), profile.GetDuration(GraphDurationTestFixtures.Utc(3)));
    }

    [Fact]
    public void NegativeRawFractionOnTheLastIncludedTickIsInvalidBeforeCeiling()
    {
        // Arrange
        GraphDurationSection[] input = [GraphDurationTestFixtures.Affine(0, 2, 0, 0, -1, 2)];

        // Act
        var error = Record.Exception(() => GraphDurationProfile.Create(input));

        // Assert
        var failure = Assert.IsType<GraphDurationException>(error);
        Assert.Equal(GraphDurationFailureReason.NegativeDuration, failure.DurationReason);
    }

    [Fact]
    public void NegativeExtrapolationAtTheExcludedEndIsNotADefinedValue()
    {
        // Arrange
        GraphDurationSection[] input = [GraphDurationTestFixtures.Affine(0, 1, 0, 0, -1, 2)];

        // Act
        var profile = GraphDurationProfile.Create(input);

        // Assert
        Assert.Equal(TimeSpan.Zero, profile.GetDuration(GraphDurationTestFixtures.Utc(0)));
        Assert.True(profile.IsFifo);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(long.MinValue)]
    public void NonpositiveAffineRatesAreClassifiedAtPreparation(
        long elapsed
    )
    {
        // Arrange
        GraphDurationSection[] input = [GraphDurationTestFixtures.Affine(0, 1, 0, 0, 1, elapsed)];

        // Act
        var error = Record.Exception(() => GraphDurationProfile.Create(input));

        // Assert
        var failure = Assert.IsType<GraphDurationException>(error);
        Assert.Equal(GraphDurationFailureReason.InvalidRate, failure.DurationReason);
    }

    [Theory]
    [InlineData(4, 4, GraphTimeFailureReason.EmptyWindow)]
    [InlineData(5, 4, GraphTimeFailureReason.ReversedWindow)]
    public void IndividualBadDomainsAreNotHealedByAnOverlappingValidSection(
        long start,
        long end,
        GraphTimeFailureReason expected
    )
    {
        // Arrange
        GraphDurationSection[] input =
        [
            GraphDurationTestFixtures.Constant(0, 10, 1),
            GraphDurationTestFixtures.Constant(start, end, 1),
        ];

        // Act
        var error = Record.Exception(() => GraphDurationProfile.Create(input));

        // Assert
        var failure = Assert.IsType<GraphTimeException>(error);
        Assert.Equal(expected, failure.Reason);
    }

    [Fact]
    public void APrecisionCollapsedSectionIsNotHealedByItsNeighbor()
    {
        // Arrange
        GraphDurationSection[] input =
        [
            GraphDurationTestFixtures.Constant(0, 30, 1),
            GraphDurationTestFixtures.Constant(11, 19, 1),
        ];

        // Act
        var error = Record.Exception(() => GraphDurationProfile.Create(input, GraphTimePolicy.Microseconds));

        // Assert
        var failure = Assert.IsType<GraphTimeException>(error);
        Assert.Equal(GraphTimeFailureReason.CollapsedWindow, failure.Reason);
    }

    [Fact]
    public void StoredDomainAndOriginFloorButRequestedDepartureRetainsItsFineTick()
    {
        // Arrange
        GraphDurationSection[] input = [GraphDurationTestFixtures.Affine(9, 39, 0, 9, 1, 1)];

        // Act
        var profile = GraphDurationProfile.Create(input, GraphTimePolicy.Microseconds);
        var actual = profile.GetDuration(GraphDurationTestFixtures.Utc(29));

        // Assert
        Assert.Equal(GraphDurationTestFixtures.Window(0, 30), profile.GetWindow(0));
        Assert.Equal(TimeSpan.FromTicks(29), actual);
    }

    [Fact]
    public void StrictStoredOriginLossUsesTheSharedTimePolicyFailure()
    {
        // Arrange
        GraphDurationSection[] input = [GraphDurationTestFixtures.Affine(0, 30, 10, 9, 1, 1)];
        var policy = new GraphTimePolicy(GraphTimePrecision.Microseconds, GraphTimePrecisionLoss.Reject);

        // Act
        var error = Record.Exception(() => GraphDurationProfile.Create(input, policy));

        // Assert
        var failure = Assert.IsType<GraphTimeException>(error);
        Assert.Equal(GraphTimeFailureReason.PrecisionLoss, failure.Reason);
    }

    [Fact]
    public void StrictStoredDomainPrecisionIsNotReplacedByTheDefaultFloorPolicy()
    {
        // Arrange
        GraphDurationSection[] input = [GraphDurationTestFixtures.Constant(9, 39, 1)];
        var policy = new GraphTimePolicy(GraphTimePrecision.Microseconds, GraphTimePrecisionLoss.Reject);

        // Act
        var error = Record.Exception(() => GraphDurationProfile.Create(input, policy));

        // Assert
        var failure = Assert.IsType<GraphTimeException>(error);
        Assert.Equal(GraphTimeFailureReason.PrecisionLoss, failure.Reason);
        Assert.Equal(GraphDurationTestFixtures.Window(9, 39), failure.OriginalWindow);
    }

    [Fact]
    public void ConverterRunsOncePerNonUtcSourceFieldAndActualNonUtcQuery()
    {
        // Arrange
        var calls = 0;
        var policy = new GraphTimePolicy(
            inputConverter: value =>
            {
                calls++;

                return GraphDurationTestFixtures.Utc(value.Ticks + 1000);
            });

        GraphDurationSection[] input =
        [
            new GraphDurationSection.Affine(
                new GraphTimeWindow(new DateTime(100), new DateTime(120)),
                TimeSpan.FromTicks(20),
                new DateTime(110),
                1,
                1),
        ];

        // Act
        var profile = GraphDurationProfile.Create(input, policy);
        var actual = profile.GetDuration(new DateTime(111));

        // Assert
        Assert.Equal(4, calls);
        Assert.Equal(TimeSpan.FromTicks(21), actual);
    }

    [Fact]
    public void FormalPreMinimumDomainIsValidatedThenHasNoExecutableSection()
    {
        // Arrange
        GraphDurationSection[] input =
        [
            new GraphDurationSection.Constant(
                new GraphTimeWindow(null, GraphDurationTestFixtures.Utc(0)),
                TimeSpan.Zero),
        ];

        // Act
        var profile = GraphDurationProfile.Create(input);

        // Assert
        Assert.Equal(0, profile.Count);
        Assert.Null(input[0].Window.Start);
        Assert.Equal(GraphDurationTestFixtures.Utc(0), input[0].Window.End);
    }

    [Fact]
    public void AnEmptyOperationalDomainDoesNotConcealAnInvalidRate()
    {
        // Arrange
        GraphDurationSection[] input =
        [
            new GraphDurationSection.Affine(
                new GraphTimeWindow(null, GraphDurationTestFixtures.Utc(0)),
                TimeSpan.Zero,
                GraphDurationTestFixtures.Utc(0),
                0,
                0),
        ];

        // Act
        var error = Record.Exception(() => GraphDurationProfile.Create(input));

        // Assert
        var failure = Assert.IsType<GraphDurationException>(error);
        Assert.Equal(GraphDurationFailureReason.InvalidRate, failure.DurationReason);
    }

    [Fact]
    public void PreparedRawInfinityRemainsDifferentFromTheFiniteMaximumEndpoint()
    {
        // Arrange
        GraphDurationSection[] input =
        [
            new GraphDurationSection.Constant(
                new GraphTimeWindow(null, null),
                TimeSpan.Zero),
        ];

        // Act
        var profile = GraphDurationProfile.Create(input);

        // Assert
        Assert.Null(
            profile.GetWindow(0)
                .Start);

        Assert.Null(
            profile.GetWindow(0)
                .End);

        Assert.Equal(TimeSpan.Zero, profile.GetDuration(DateTime.SpecifyKind(DateTime.MaxValue, DateTimeKind.Utc)));
    }

    [Fact]
    public void AValidWideDurationIsKeptUntilItsExplicitNativeProjection()
    {
        // Arrange
        GraphDurationSection[] input = [GraphDurationTestFixtures.Affine(0, 2, long.MaxValue, 0, 1, 1)];
        var profile = GraphDurationProfile.Create(input);
        var exact = profile.GetExactDurationTicks(1);

        // Act
        var error = Record.Exception(() => profile.GetDuration(GraphDurationTestFixtures.Utc(1)));

        // Assert
        Assert.Equal((Int128)long.MaxValue + 1, exact);
        var failure = Assert.IsType<GraphDurationException>(error);
        Assert.Equal(GraphDurationFailureReason.NotRepresentable, failure.DurationReason);
    }

    [Fact]
    public void ADefinedGapDoesNotAcquireAnImplicitZeroDuration()
    {
        // Arrange
        var profile = GraphDurationProfile.Create([GraphDurationTestFixtures.Constant(0, 1, 0)]);

        // Act
        var error = Record.Exception(() => profile.GetDuration(GraphDurationTestFixtures.Utc(1)));

        // Assert
        var failure = Assert.IsType<GraphDurationException>(error);
        Assert.Equal(GraphDurationFailureReason.MissingDuration, failure.DurationReason);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnsupportedOrNullRawSectionsAreClassifiedWithoutACallbackFallback(
        bool isNull
    )
    {
        // Arrange
        GraphDurationSection[] input =
        [
            isNull
                ? null!
                : new UnknownSection(GraphDurationTestFixtures.Window(0, 1)),
        ];

        // Act
        var error = Record.Exception(() => GraphDurationProfile.Create(input));

        // Assert
        var failure = Assert.IsType<GraphDurationException>(error);
        Assert.Equal(GraphDurationFailureReason.InvalidSection, failure.DurationReason);
    }

    private sealed record UnknownSection(
        GraphTimeWindow Domain
    ) : GraphDurationSection(Domain);
}
