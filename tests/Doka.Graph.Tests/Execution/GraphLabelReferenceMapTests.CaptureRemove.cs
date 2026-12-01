namespace Doka.Graph.Tests;

public sealed partial class GraphLabelReferenceMapTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CaptureRemove_AbsentOrMismatchedRetirement_PreservesTheCurrentEntryAndPrimary(
        bool absent
    )
    {
        // Arrange
        var execution = CreateScope(3);
        using var arena = new GraphSearchLabelArena<Payload>(execution);
        using var map = new GraphLabelReferenceMap<int, Payload>(arena, EqualityComparer<int>.Default);
        var current = Create(arena, 1);
        var other = Create(arena, 2);
        map.Put(1, current);
        var primary = new IOException("preserved primary");

        // Act
        var error = map.CaptureRemove(
            absent
                ? 2
                : 1,
            other,
            primary);

        var retained = execution.RetainedRecords;
        var published = map[1];
        arena.CaptureRelease(current, null);
        arena.CaptureRelease(other, null);

        // WHY: Release the label-reference map after arena references are dropped, before asserting the
        // retained-state ledger is zero.
        // ReSharper disable once DisposeOnUsingVariable
        map.Dispose();

        // Assert
        Assert.Same(primary, error);
        Assert.Equal(current, published);
        Assert.Equal(3, retained);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public void CaptureRemove_OldExpectedIndex_CannotRemoveItsPublishedReplacement()
    {
        // Arrange
        var execution = CreateScope(3);
        using var arena = new GraphSearchLabelArena<Payload>(execution);
        using var map = new GraphLabelReferenceMap<int, Payload>(arena, EqualityComparer<int>.Default);
        var old = Create(arena, 1);
        map.Put(1, old);
        var replacement = Create(arena, 2);
        map.Put(1, replacement);

        // Act
        var error = map.CaptureRemove(1, old, null);
        var published = map[1];
        var oldValue = arena.Borrow(old)
            .Value;

        arena.CaptureRelease(old, null);
        arena.CaptureRelease(replacement, null);

        // WHY: Release the label-reference map after arena references are dropped, before asserting the
        // retained-state ledger is zero.
        // ReSharper disable once DisposeOnUsingVariable
        map.Dispose();

        // Assert
        Assert.Null(error);
        Assert.Equal(replacement, published);
        Assert.Equal(1, oldValue);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void CaptureRemove_ComparerFailureAtEitherRetirementLookup_PreservesTheEntryAliasAndCount(
        int phase
    )
    {
        // Arrange
        var execution = CreateScope(2);
        using var arena = new GraphSearchLabelArena<Payload>(execution);
        var marker = new IOException("controlled removal comparer");
        var comparer = new PublicationComparer(marker);
        using var map = new GraphLabelReferenceMap<string, Payload>(arena, comparer);
        var index = Create(arena, 1);
        map.Put("node", index);
        arena.CaptureRelease(index, null);
        comparer.Arm(phase);

        // Act
        var error = map.CaptureRemove("node", index, null);
        var retained = execution.RetainedRecords;
        var published = map["node"];
        var value = arena.Borrow(published)
            .Value;

        // WHY: Release the label-reference map after arena references are dropped, before asserting the
        // retained-state ledger is zero.
        // ReSharper disable once DisposeOnUsingVariable
        map.Dispose();

        // Assert
        Assert.Same(marker, error);
        Assert.Equal(index, published);
        Assert.Equal(1, value);
        Assert.Equal(2, retained);
        Assert.False(map.CleanupFailed);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public void CaptureRemove_SuccessfulRetirement_DropsOnlyItsMapOwnerWhileTheChildKeepsItsOriginalParent()
    {
        // Arrange
        var execution = CreateScope(3);
        using var arena = new GraphSearchLabelArena<Payload>(execution);
        using var map = new GraphLabelReferenceMap<int, Payload>(arena, EqualityComparer<int>.Default);
        var parent = Create(arena, 1);
        map.Put(1, parent);
        var ticket = arena.Reserve(parent);
        var child = arena.Commit(in ticket, new Payload(2));
        arena.CaptureRelease(parent, null);
        var primary = new IOException("independent primary");

        // Act
        var error = map.CaptureRemove(1, parent, primary);
        var retained = execution.RetainedRecords;
        var predecessorValue = arena.Borrow(arena.Parent(child))
            .Value;

        var duplicate = map.CaptureRemove(1, parent, null);
        arena.CaptureRelease(child, null);

        // Assert
        Assert.Same(primary, error);
        Assert.Null(duplicate);
        Assert.Empty(map);
        Assert.Equal(2, retained);
        Assert.Equal(1, predecessorValue);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public void CaptureRemove_Removal_StillReleasesItsMapRecordAfterAnIndependentStaleAliasCleanupFailure()
    {
        // Arrange
        var execution = CreateScope(2);
        using var arena = new GraphSearchLabelArena<Payload>(execution);
        using var map = new GraphLabelReferenceMap<int, Payload>(arena, EqualityComparer<int>.Default);
        var index = Create(arena, 1);
        map.Put(1, index);
        arena.CaptureRelease(index, null);

        // WHY: Inject a stale map alias by releasing its actual label, without changing the counter directly.
        arena.CaptureRelease(index, null);
        var primary = new IOException("independent primary");

        // Act
        var error = map.CaptureRemove(1, index, primary);

        // Assert
        var errors = Assert
            .IsType<AggregateException>(error)
            .Flatten()
            .InnerExceptions;

        Assert.Contains(primary, errors);
        Assert.Contains(errors, failure => failure is InvalidOperationException);
        Assert.True(map.CleanupFailed);
        Assert.Empty(map);
        Assert.Equal(0, execution.RetainedRecords);
    }
}
