namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyOwnershipTests
{
    [Theory]
    [InlineData(2, false)]
    [InlineData(3, true)]
    public async Task Add_RealAgendaDescriptionAndTicket_HaveIndependentlyReservedOwnership(
        long cap,
        bool queued
    )
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = cap },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var state = new GraphJourneyStateStore<string, int>(
            execution,
            StringComparer.Ordinal,
            Request(),
            GraphJourneyReduction.None,
            false,
            new GraphJourneyDiagnostics());

        var root = state.Initial(Node("S"));
        var work = new OwnedWork(execution, state, root);
        state.CaptureRelease(root, null);
        var agenda = new GraphJourneyAgenda<string, int>(execution);

        // Act
        var error = Record.Exception(() => agenda.Add(work));
        var retained = execution.RetainedRecords;

        if (!queued)
        {
            await work.DisposeAsync();
        }

        await agenda.DisposeAsync();
        state.Dispose();

        // Assert
        Assert.Equal(queued, error is null);
        Assert.Equal(cap, retained);
        Assert.Equal(0, execution.RetainedRecords);
    }
}
