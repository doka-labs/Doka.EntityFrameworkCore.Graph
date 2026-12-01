namespace Doka.Graph.Tests;

public sealed partial class GraphSearchLabelArenaTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Commit_ForeignTickets_CannotConsumeTheOtherArenasPendingOwner(
        bool commit
    )
    {
        // Arrange
        var firstScope = Scope(1);
        var secondScope = Scope(1);
        using var first = new GraphSearchLabelArena<Payload>(firstScope);
        using var second = new GraphSearchLabelArena<Payload>(secondScope);
        var firstTicket = first.Reserve();
        var secondTicket = second.Reserve();

        // Act
        var error = Record.Exception(() =>
        {
            if (commit)
            {
                // WHY: Record.Exception completes this callback before second is disposed.
                // ReSharper disable once AccessToDisposedClosure
                second.Commit(in firstTicket, new Payload("foreign"));
            }
            else
            {
                // WHY: Record.Exception completes this callback before second is disposed.
                // ReSharper disable once AccessToDisposedClosure
                second.Cancel(in firstTicket, null);
            }
        });

        var firstIndex = first.Commit(in firstTicket, new Payload("first"));
        var secondIndex = second.Commit(in secondTicket, new Payload("second"));
        first.CaptureRelease(firstIndex, null);
        second.CaptureRelease(secondIndex, null);

        // Assert
        Assert.IsType<InvalidOperationException>(error);
        Assert.Equal(0, firstScope.RetainedRecords);
        Assert.Equal(0, secondScope.RetainedRecords);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Commit_ConsumedTickets_CannotCommitOrCancelANewerIssuance(
        bool previouslyCommitted
    )
    {
        // Arrange
        var execution = Scope(1);
        using var arena = new GraphSearchLabelArena<Payload>(execution);
        var old = arena.Reserve();

        if (previouslyCommitted)
        {
            var index = arena.Commit(in old, new Payload("old"));
            arena.CaptureRelease(index, null);
        }
        else
        {
            arena.Cancel(in old, null);
        }

        var current = arena.Reserve();

        // Act
        // WHY: Record.Exception completes this callback before arena is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var commit = Record.Exception(() => arena.Commit(in old, new Payload("stale")));

        // WHY: Record.Exception completes this callback before arena is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var cancel = Record.Exception(() => arena.Cancel(in old, null));
        var retained = execution.RetainedRecords;
        var live = arena.Commit(in current, new Payload("current"));
        var value = arena.Borrow(live)
            .Value;

        arena.CaptureRelease(live, null);

        // Assert
        Assert.IsType<InvalidOperationException>(commit);
        Assert.IsType<InvalidOperationException>(cancel);
        Assert.Equal(1, retained);
        Assert.Equal("current", value);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public void Commit_PendingParentReference_SurvivesItsCallersReleaseAndTransfersIntoTheChild()
    {
        // Arrange
        var execution = Scope(2);
        using var arena = new GraphSearchLabelArena<Payload>(execution);
        var parent = Create(arena, "parent");
        var reservation = arena.Reserve(parent);
        arena.CaptureRelease(parent, null);

        // Act
        var child = arena.Commit(in reservation, new Payload("child"));
        var predecessor = arena.Parent(child);
        var oldValue = arena.Borrow(predecessor)
            .Value;

        var retained = execution.RetainedRecords;
        var cleanup = arena.CaptureRelease(child, null);

        // Assert
        Assert.Equal(parent, predecessor);
        Assert.Equal("parent", oldValue);
        Assert.Equal(2, retained);
        Assert.Null(cleanup);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public void Commit_FailedConstruction_CompensatesParentAndPayloadAndPreservesTheOriginalObject()
    {
        // Arrange
        var execution = Scope(2);
        using var arena = new GraphSearchLabelArena<Payload>(execution);
        var parent = Create(arena, "parent");
        var reservation = arena.Reserve(parent);
        arena.CaptureRelease(parent, null);
        var marker = new IOException("controlled payload construction");
        Exception? error = null;

        // Act
        try
        {
            arena.Commit(in reservation, Construct(marker));
        }
        catch (Exception primary)
        {
            error = arena.Cancel(in reservation, primary);
        }

        var reused = Create(arena, "reused");
        arena.CaptureRelease(reused, null);

        // Assert
        Assert.Same(marker, error);
        Assert.Equal(parent, reused);
        Assert.False(arena.CleanupFailed);
        Assert.Equal(0, execution.RetainedRecords);
    }
}
