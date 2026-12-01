namespace Doka.Graph.Tests;

public sealed partial class CalendarCountTests
{
    [Theory]
    [InlineData("SelectedOmission", GraphGeneratedWindowPolicy.SkipOccurrence)]
    [InlineData("SelectedFailure", GraphGeneratedWindowPolicy.Error)]
    public void AddBoundaries_EverySelectedPartner_IsValidatedBeforeALogicalOccurrenceCanBeCounted(
        string caseId,
        GraphGeneratedWindowPolicy policy
    )
    {
        // Arrange
        var scope = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 8 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var starts = CalendarClockCandidates.Create(scope, 15, 75);
        var ends = CalendarClockCandidates.Create(scope, 45, 60);
        var selected = new CalendarResolvedOccurrence(scope);
        Exception? failure = null;

        // Act
        try
        {
            CalendarWindowComposer.AddBoundaries(
                ref selected,
                ref starts,
                ref ends,
                GraphBoundaryPairing.Corresponding,
                policy);
        }
        catch (Exception error)
        {
            failure = error;
        }

        var validLogicalPositions = failure is null && selected.Count > 0
            ? 1
            : 0;

        GraphReadCleanup.Throw(selected.Release(ends.Release(starts.Release())));

        // Assert
        Assert.NotEmpty(caseId);
        Assert.Equal(
            policy is GraphGeneratedWindowPolicy.SkipOccurrence
                ? 1
                : 0,
            validLogicalPositions);

        if (policy is GraphGeneratedWindowPolicy.Error)
        {
            Assert.Equal(
                GraphRecurrenceFailureReason.ReversedGeneratedWindow,
                Assert.IsType<GraphRecurrenceException>(failure)
                    .Reason);
        }
        else
        {
            Assert.Null(failure);
        }

        Assert.Equal(0, scope.RetainedRecords);
    }
}
