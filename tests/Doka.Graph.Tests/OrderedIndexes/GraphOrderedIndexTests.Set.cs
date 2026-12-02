namespace Doka.Graph.Tests;

public sealed partial class GraphOrderedIndexTests
{
    [Fact]
    public void Set_ExplicitNullOrderAndDuplicateNullKeys_RemainValid()
    {
        // Arrange
        var index = new GraphOrderedIndex<long, long, string?>(
            new GraphReference<long>(7),
            Comparer<string?>.Create(static (left, right) => StringComparer.Ordinal.Compare(left, right)),
            NodeOrder(),
            EqualityComparer<NodeReference<long, long>>.Default,
            EqualityComparer<long>.Default);

        // Act
        index.Set(Node(3), null, CancellationToken.None);
        index.Set(Node(1), "b", CancellationToken.None);
        index.Set(Node(2), null, CancellationToken.None);
        var actual = index
            .Enumerate(false, new GraphQueryOptions(), CancellationToken.None)
            .Select(entry => entry.Reference.Key)
            .ToArray();

        // Assert
        Assert.Equal(new long[] { 2, 3, 1 }, actual);
    }

    [Fact]
    public void Set_CanceledMutation_LeavesTheExistingIndexUntouched()
    {
        // Arrange
        var index = Seed();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        // Act
        var cancellationToken = cancellation.Token;
        var failure = Record.Exception(() => index.Set(Node(1), -100, cancellationToken));
        index.TryGet(Node(1), out var retained, CancellationToken.None);

        // Assert
        Assert.IsType<OperationCanceledException>(failure);
        Assert.Equal(5, retained.SortKey);
        Assert.Equal(4, index.Count);
    }

    [Fact]
    public void Set_ForeignGraphReference_IsRejectedBeforeAnyChange()
    {
        // Arrange
        var index = Seed();
        var foreign = new NodeReference<long, long>(new GraphReference<long>(8), 1);

        // Act
        var failure = Record.Exception(() => index.Set(foreign, 10, CancellationToken.None));

        // Assert
        Assert.IsType<ArgumentException>(failure);
        Assert.Equal(4, index.Count);
    }

    [Fact]
    public void Set_RejectedReplacement_PreservesPriorEntryAndReferenceLookup()
    {
        // Arrange
        var index = new GraphOrderedIndex<long, long, int>(
            new GraphReference<long>(7),
            Comparer<int>.Default,
            Comparer<NodeReference<long, long>>.Create(static (_, _) => 0),
            EqualityComparer<NodeReference<long, long>>.Default,
            EqualityComparer<long>.Default);

        index.Set(Node(1), 1, CancellationToken.None);
        index.Set(Node(2), 2, CancellationToken.None);

        // Act
        var failure = Record.Exception(() => index.Set(Node(1), 2, CancellationToken.None));
        var found = index.TryGet(Node(1), out var retained, CancellationToken.None);
        var actual = index
            .Enumerate(false, new GraphQueryOptions(), CancellationToken.None)
            .Select(entry => entry.Reference.Key)
            .ToArray();

        // Assert
        Assert.IsType<InvalidOperationException>(failure);
        Assert.True(found);
        Assert.Equal(1, retained.SortKey);
        Assert.Equal(2, index.Count);
        Assert.Equal(new long[] { 1, 2 }, actual);
    }
}
