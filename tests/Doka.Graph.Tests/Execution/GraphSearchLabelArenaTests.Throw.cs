namespace Doka.Graph.Tests;

public sealed partial class GraphSearchLabelArenaTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Throw_PendingCompensationAndDisposal_ReleaseOwnersAfterCancellationOrElapsedExhaustion(
        bool elapsed,
        bool compensate
    )
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        var clock = new TestClock();
        var execution = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxRetainedSearchStates = 3,
                MaxElapsedTime = elapsed
                    ? TimeSpan.FromTicks(1)
                    : null,
            },
            clock,
            observations: null,
            cancellationToken: cancellation.Token);

        var arena = new GraphSearchLabelArena<Payload>(execution);
        var parent = Create(arena, "parent");
        var pending = arena.Reserve(parent);

        if (elapsed)
        {
            clock.Ticks = 1;
        }
        else
        {
            cancellation.Cancel();
        }

        // Act
        var error = Record.Exception(() =>
        {
            if (compensate)
            {
                // WHY: Record.Exception runs this cleanup inline; no callback escapes the arena-owning test scope.
                // ReSharper disable once AccessToDisposedClosure
                GraphReadCleanup.Throw(arena.Cancel(in pending, null));
            }

            // WHY: Record.Exception runs this cleanup inline; no callback escapes the arena-owning test scope.
            // ReSharper disable once AccessToDisposedClosure
            arena.Dispose();
        });

        arena.Dispose();
        var reuse = Record.Exception(() => arena.Commit(in pending, new Payload("late")));

        // Assert
        Assert.Null(error);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.IsType<ObjectDisposedException>(reuse);
    }
}
