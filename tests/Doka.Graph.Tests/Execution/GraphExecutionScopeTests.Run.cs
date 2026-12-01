namespace Doka.Graph.Tests;

public sealed partial class GraphExecutionScopeTests
{
    [Theory]
    [InlineData(0, GraphBudgetKind.ExaminedTransitions)]
    [InlineData(1, GraphBudgetKind.ExaminedTransitions)]
    [InlineData(17, GraphBudgetKind.ExaminedTransitions)]
    [InlineData(128, GraphBudgetKind.ExaminedTransitions)]
    [InlineData(0, GraphBudgetKind.RetainedSearchStates)]
    [InlineData(1, GraphBudgetKind.RetainedSearchStates)]
    [InlineData(17, GraphBudgetKind.RetainedSearchStates)]
    [InlineData(128, GraphBudgetKind.RetainedSearchStates)]
    public async Task Run_ConcurrentSubphases_CannotOverbookTheSharedLimit(
        int limit,
        GraphBudgetKind dimension
    )
    {
        // Arrange
        var scope = new GraphExecutionScope(
            OptionsFor(dimension, limit),
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var attempts = new Task<bool>[128];

        // Act
        for (var index = 0; index < attempts.Length; index++)
        {
            attempts[index] = Task.Run(() => TryAcquireOne(scope, dimension), TestContext.Current.CancellationToken);
        }

        var outcomes = await Task.WhenAll(attempts);
        var accepted = 0;

        // WHY: Count the completed acquisition outcomes explicitly before asserting the shared limit.
        // ReSharper disable once LoopCanBeConvertedToQuery
        foreach (var outcome in outcomes)
        {
            if (outcome)
            {
                accepted++;
            }
        }

        // Assert
        Assert.Equal(limit, accepted);
        Assert.Equal(
            limit,
            dimension is GraphBudgetKind.ExaminedTransitions
                ? scope.ExaminedTransitions
                : scope.RetainedRecords);
    }

    [Fact]
    public async Task Run_ConcurrentOwners_ReleaseTheirOwnCapacityWithoutLostUpdates()
    {
        // Arrange
        var scope = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 128 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        scope.Retain(128);
        var releases = new Task[128];

        // Act
        for (var index = 0; index < releases.Length; index++)
        {
            releases[index] = Task.Run(() => scope.Release(1), TestContext.Current.CancellationToken);
        }

        await Task.WhenAll(releases);

        // Assert
        Assert.Equal(0, scope.RetainedRecords);
    }

    [Fact]
    public async Task Run_ConcurrentInvalid_ReleaseCannotDriveTheCounterBelowZero()
    {
        // Arrange
        var scope = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 1 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        scope.Retain(1);
        var attempts = new Task<Exception?>[32];

        // Act
        for (var index = 0; index < attempts.Length; index++)
        {
            attempts[index] = Task.Run(
                () => Record.Exception(() => scope.Release(1)),
                TestContext.Current.CancellationToken);
        }

        var errors = await Task.WhenAll(attempts);
        var released = 0;
        var rejected = 0;

        foreach (var error in errors)
        {
            if (error is null)
            {
                released++;
            }
            else if (error is InvalidOperationException)
            {
                rejected++;
            }
        }

        // Assert
        Assert.Equal(1, released);
        Assert.Equal(31, rejected);
        Assert.Equal(0, scope.RetainedRecords);
    }
}
