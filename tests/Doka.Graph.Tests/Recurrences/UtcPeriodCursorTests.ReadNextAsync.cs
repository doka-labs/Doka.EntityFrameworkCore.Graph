namespace Doka.Graph.Tests;

public sealed partial class UtcPeriodCursorTests
{
    [Fact]
    public async Task ReadNextAsync_LastOriginalStartBeforeTheFirstWindow_ProvesEmptyWithoutRetainedRecords()
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 0 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var rule = GraphRecurrencePreparation.Prepare(GraphRecurrenceTestFixtures.Rule(10, 11, 7, lastStart: 9));
        var cursor = rule.Open(new GraphTickRange(0, 20), execution);

        // Act
        var batch = await cursor.ReadNextAsync(1, TestContext.Current.CancellationToken);
        await cursor.DisposeAsync();

        // Assert
        Assert.Null(batch);
        Assert.True(cursor.Coverage.IsComplete);
        Assert.Equal(20, cursor.Coverage.ProvenUntilExclusive);
        Assert.Equal(0, execution.RetainedRecords);
    }
}
