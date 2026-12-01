namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyContractTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AcquireTransition_OneExplicitDurationAuthority_IsValidWithoutOpeningTheAlternativeSource(
        bool contributions
    )
    {
        // Arrange
        var source = new JourneyLiteralDurations(
        [
            new GraphDurationContribution(
                new GraphJourneyTemporalRange(null, null),
                new GraphDurationFunction(7, 0, 1),
                0),
        ]);

        var facts = new GraphJourneyEdgeFacts<string, int>(
            new GraphArc<string, int>(
                "T",
                11,
                EdgeKind.Directed,
                false,
                true,
                true,
                false),
            Node("T"),
            contributions
                ? null
                : TimeSpan.FromTicks(7),
            contributions
                ? source
                : null);

        var execution = Scope();

        // Act
        execution.AcquireTransition();
        var error = Record.Exception(facts.ValidateDurationSelection);

        // Assert
        Assert.Null(error);
        Assert.Equal(
            contributions
                ? null
                : TimeSpan.FromTicks(7),
            facts.ConstantDuration);

        Assert.Same(
            contributions
                ? source
                : null,
            facts.DurationSource);

        Assert.Equal(0, source.OpenCalls);
        Assert.Equal(1, execution.ExaminedTransitions);
    }

    [Theory]
    [InlineData(7)]
    [InlineData(8)]
    public void AcquireTransition_SelectingTwoDurationAuthorities_ConflictsEvenWhenTheirRawValuesAgree(
        long contributionTicks
    )
    {
        // Arrange
        var source = new JourneyLiteralDurations(
        [
            new GraphDurationContribution(
                new GraphJourneyTemporalRange(null, null),
                new GraphDurationFunction(contributionTicks, 0, 1),
                0),
        ]);

        var facts = new GraphJourneyEdgeFacts<string, int>(
            new GraphArc<string, int>(
                "T",
                11,
                EdgeKind.Directed,
                false,
                true,
                true,
                false),
            Node("T"),
            TimeSpan.FromTicks(7),
            source);

        var execution = Scope();

        // Act
        execution.AcquireTransition();
        var error = Record.Exception(facts.ValidateDurationSelection);

        // Assert
        var conflict = Assert.IsType<GraphDurationException>(error);
        Assert.Equal(GraphDurationFailureReason.ConflictingSources, conflict.DurationReason);
        Assert.Equal(GraphErrorCode.InvalidData, conflict.Code);
        Assert.Equal(7, (int)GraphDurationFailureReason.ConflictingSources);
        Assert.Equal(3, (int)GraphDurationFailureReason.ConflictingSections);
        Assert.Equal(6, (int)GraphDurationFailureReason.NotRepresentable);
        Assert.Equal(0, source.OpenCalls);
        Assert.Equal(1, execution.ExaminedTransitions);
    }

    [Fact]
    public void AcquireTransition_MissingDuration_StaysRawValidUntilADepartureActuallyRequiresAValue()
    {
        // Arrange
        var facts = new GraphJourneyEdgeFacts<string, int>(
            new GraphArc<string, int>(
                "T",
                11,
                EdgeKind.Directed,
                false,
                true,
                true,
                false),
            Node("T"),
            null);

        var execution = Scope();

        // Act
        execution.AcquireTransition();
        var error = Record.Exception(facts.ValidateDurationSelection);

        // Assert
        Assert.Null(error);
        Assert.Null(facts.ConstantDuration);
        Assert.Null(facts.DurationSource);
        Assert.Equal(1, execution.ExaminedTransitions);
    }

    [Fact]
    public void AcquireTransition_ASingleNegativeConstant_RetainsTheExistingValueFailureAfterSourceSelection()
    {
        // Arrange
        var negative = TimeSpan.FromTicks(-1);
        var facts = new GraphJourneyEdgeFacts<string, int>(
            new GraphArc<string, int>(
                "T",
                11,
                EdgeKind.Directed,
                false,
                true,
                true,
                false),
            Node("T"),
            negative);

        var execution = Scope();

        // Act
        execution.AcquireTransition();
        var selectionError = Record.Exception(facts.ValidateDurationSelection);
        var valueError = Record.Exception(() => GraphDurationArithmetic.Constant(negative));

        // Assert
        Assert.Null(selectionError);
        Assert.Equal(negative, facts.ConstantDuration);
        Assert.Equal(
            GraphDurationFailureReason.NegativeDuration,
            Assert.IsType<GraphDurationException>(valueError)
                .DurationReason);

        Assert.Equal(1, execution.ExaminedTransitions);
    }
}
