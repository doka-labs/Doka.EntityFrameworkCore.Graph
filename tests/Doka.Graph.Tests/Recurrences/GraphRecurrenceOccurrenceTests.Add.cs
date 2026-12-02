namespace Doka.Graph.Tests;

public sealed partial class GraphRecurrenceOccurrenceTests
{
    [Fact]
    public void Add_OmittedFirstPartner_DoesNotRenumberTheSecondSelection()
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 1 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var selected = new CalendarResolvedOccurrence(execution);

        // Act
        selected.Add(10, 10, GraphGeneratedWindowPolicy.SkipOccurrence);
        selected.Add(20, 30, GraphGeneratedWindowPolicy.SkipOccurrence);
        var count = selected.Count;
        var partner = selected.PartnerAt(0);
        GraphReadCleanup.Throw(selected.Release());

        // Assert
        Assert.Equal(1, count);
        Assert.Equal(1, partner);
        Assert.Equal(0, execution.RetainedRecords);
    }
}
