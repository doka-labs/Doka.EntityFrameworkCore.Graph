namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Guards command-producer token retirement independently of mutable Host callback state.</summary>
public sealed class GraphNativeProducerRetirementTests
{
    private readonly GraphDatabaseFixture _fixture;

    public GraphNativeProducerRetirementTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Exercises normal producer completion and lease-wide retirement on every selected server.</summary>
    public static TheoryData<string, bool> Cases
    {
        get
        {
            var result = new TheoryData<string, bool>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                result.Add(targets[index].Alias, false);
                result.Add(targets[index].Alias, true);
            }

            return result;
        }
    }

    /// <summary>A copied expired producer cannot clear a newer command's owner after either retirement route.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task Retire_ExpiredProducer_CannotEndTheNextCommand(
        string target,
        bool retireLease
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var execution =
            new GraphExecutionScope(new GraphQueryOptions { MaxRetainedSearchStates = 128 }, cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            context
                .Graph<NativeDirectedGraph>()
                .InGraph(702L)
                .Binding,
            execution,
            boundary,
            cancellationToken);

        var observation = new MySqlGraphCommandExecutionObservation(frame.Lease, boundary);
        var first = observation.Begin(
            MySqlGraphCommandExecutionObservation.Envelope.Protection(
                cleanup: false,
                sql: "SELECT 1",
                parameters: null));

        var expired = first;

        // Act
        if (retireLease)
        {
            observation.Retire();
        }
        else
        {
            first.Dispose();
        }

        using var current = observation.Begin(
            MySqlGraphCommandExecutionObservation.Envelope.Metadata(
                cleanup: false,
                sql: "SELECT 2",
                parameters: []));

        expired.Dispose();
        var currentRemainsOwned = observation.IsActive;

        // WHY: Release current before the following parent proof/frame finalization (var completed =
        // !observation.IsActive;); otherwise retained child ownership changes the tested completion/accounting
        // boundary.
        // ReSharper disable once DisposeOnUsingVariable
        current.Dispose();
        var completed = !observation.IsActive;
        await frame.CompleteAsync(cancellationToken);

        // WHY: The explicit release of frame creates the expired/released-owner state tested by the following
        // operation (Assert.True(currentRemainsOwned);); automatic scope cleanup occurs too late.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.True(currentRemainsOwned);
        Assert.True(completed);
        Assert.True(boundary.GatesReleased);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
