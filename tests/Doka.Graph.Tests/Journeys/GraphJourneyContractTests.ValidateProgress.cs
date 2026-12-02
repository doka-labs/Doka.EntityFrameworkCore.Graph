namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyContractTests
{
    [Theory]
    [InlineData("current-request")]
    [InlineData("previous-request")]
    [InlineData("prefix")]
    [InlineData("completion")]
    [InlineData("global-tail")]
    [InlineData("premature-null")]
    public void ValidateProgress_CoverageProgress_RejectsChangedIdentityRegressionAndPrematureNull(
        string failure
    )
    {
        // Arrange
        var demand = new GraphTickRange(3, 10);
        var previous = new GraphJourneyTemporalCoverage(demand, 5, false);
        var current = new GraphJourneyTemporalCoverage(demand, 7, false);
        var endOfDemand = false;

        switch (failure)
        {
            case "current-request":
                current = new GraphJourneyTemporalCoverage(new GraphTickRange(4, 10), 7, false);

                break;

            case "previous-request":
                previous = new GraphJourneyTemporalCoverage(new GraphTickRange(2, 10), 5, false);

                break;

            case "prefix":
                current = new GraphJourneyTemporalCoverage(demand, 4, false);

                break;

            case "completion":
                previous = new GraphJourneyTemporalCoverage(demand, 10, true);
                current = new GraphJourneyTemporalCoverage(demand, 10, false);

                break;

            case "global-tail":
                previous = new GraphJourneyTemporalCoverage(demand, 5, false, true);

                break;

            case "premature-null":
                endOfDemand = true;

                break;

            default:
                throw new ArgumentOutOfRangeException(nameof(failure));
        }

        // Act
        var error = Record.Exception(() => current.ValidateProgress(demand, previous, endOfDemand));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
    }

    [Theory]
    [InlineData("initial", false)]
    [InlineData("unchanged", false)]
    [InlineData("partial-source", false)]
    [InlineData("demand-only", false)]
    [InlineData("complete-source", true)]
    [InlineData("repeated-complete", true)]
    public void ValidateProgress_CoverageProgress_PreservesPartialMetadataAndSeparatesTheCompleteGlobalProof(
        string profile,
        bool expectedGlobalProof
    )
    {
        // Arrange
        var demand = new GraphTickRange(3, 10);
        GraphJourneyTemporalCoverage? previous = new GraphJourneyTemporalCoverage(demand, 5, false);
        _ = new GraphJourneyTemporalCoverage(demand, 7, false);
        GraphJourneyTemporalCoverage current;
        var endOfDemand = false;

        switch (profile)
        {
            case "initial":
                previous = null;
                current = new GraphJourneyTemporalCoverage(demand, 3, false);

                break;

            case "unchanged":
                current = new GraphJourneyTemporalCoverage(demand, 5, false);

                break;

            case "partial-source":
                current = new GraphJourneyTemporalCoverage(demand, 7, false, true);

                break;

            case "demand-only":
                current = new GraphJourneyTemporalCoverage(demand, 10, true);
                endOfDemand = true;

                break;

            case "complete-source":
                previous = new GraphJourneyTemporalCoverage(demand, 5, false, true);
                current = new GraphJourneyTemporalCoverage(demand, 10, true, true);
                endOfDemand = true;

                break;

            case "repeated-complete":
                previous = new GraphJourneyTemporalCoverage(demand, 10, true, true);
                current = new GraphJourneyTemporalCoverage(demand, 10, true, true);
                endOfDemand = true;

                break;

            default:
                throw new ArgumentOutOfRangeException(nameof(profile));
        }

        // Act
        var error = Record.Exception(() => current.ValidateProgress(demand, previous, endOfDemand));
        var completeGlobalProof = current.HasCompleteGlobalTailProof;

        // Assert
        Assert.Null(error);
        Assert.Equal(expectedGlobalProof, completeGlobalProof);

        if (profile == "partial-source")
        {
            Assert.True(current.IsSourceExhausted);
            Assert.False(current.IsComplete);
        }
    }
}
