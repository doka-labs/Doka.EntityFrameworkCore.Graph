namespace Doka.Graph.Tests;

public sealed partial class GraphPathTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Create_ReconstructionFailureAfterTheFirstStep_PreservesPrimaryAndAttemptsEveryOwner(
        bool stealReservations
    )
    {
        // Arrange
        var primary = new InvalidOperationException("reconstruction clock");
        var clock = new ReconstructionFaultClock(primary, stealReservations);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxElapsedTime = TimeSpan.FromTicks(10),
                MaxRetainedSearchStates = 20,
            },
            timeProvider: clock,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var state = new GraphSearchState<int, int>(execution, EqualityComparer<int>.Default, true, true);
        var root = state.Seed(0);
        var firstArc = new GraphArc<int, int>(
            1,
            11,
            EdgeKind.Directed,
            false,
            true,
            true,
            false);

        state.Discover(in firstArc, root, false, out var firstIndex);
        var secondArc = new GraphArc<int, int>(
            2,
            12,
            EdgeKind.Directed,
            false,
            true,
            true,
            false);

        state.Discover(in secondArc, firstIndex, false, out var targetIndex);
        var ownedBeforeProjection = execution.RetainedRecords!.Value;
        clock.Arm(execution, ownedBeforeProjection);

        // Act
        var failure = Record.Exception(() => GraphPathReconstruction.Create(
            new GraphReference<string>("fixture"),
            state,
            targetIndex,
            execution));

        var ownedAfterProjectionFailure = execution.RetainedRecords;
        var reconstructionFailure = failure;
        failure = GraphReadCleanup.Capture(state, failure);

        // Assert
        Assert.True(clock.ObservedOutputOwnership);
        Assert.True(clock.ReachedLaterStep);

        if (stealReservations)
        {
            var reconstructionFailures = Assert.IsType<AggregateException>(reconstructionFailure)
                .InnerExceptions;

            Assert.Contains(reconstructionFailures, value => ReferenceEquals(primary, value));
            var projectionRelease = Assert.Single(reconstructionFailures, value => !ReferenceEquals(primary, value));

            var failures = Assert
                .IsType<AggregateException>(failure)
                .Flatten()
                .InnerExceptions;

            Assert.Contains(failures, value => ReferenceEquals(primary, value));
            Assert.Contains(failures, value => ReferenceEquals(projectionRelease, value));
            var stateRelease = Assert.Single(
                failures,
                value => !ReferenceEquals(primary, value) && !ReferenceEquals(projectionRelease, value));

            Assert.IsType<InvalidOperationException>(projectionRelease);
            Assert.IsType<InvalidOperationException>(stateRelease);
            Assert.Equal(3, failures.Count);
            Assert.Equal(0, ownedAfterProjectionFailure);
        }
        else
        {
            Assert.Same(primary, failure);
            Assert.Equal(ownedBeforeProjection, ownedAfterProjectionFailure);
        }

        Assert.Equal(0, execution.RetainedRecords);
    }
}
