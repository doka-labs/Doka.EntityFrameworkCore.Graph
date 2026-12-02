namespace Doka.Graph.Tests;

/// <summary>Checks ordered operations against independent finite sorted reference data.</summary>
public sealed partial class GraphOrderedIndexTests
{
    private static GraphOrderedIndex<long, long, int> Seed()
    {
        var index = Create(Comparer<int>.Default);
        index.Set(Node(1), 5, CancellationToken.None);
        index.Set(Node(2), 2, CancellationToken.None);
        index.Set(Node(3), 5, CancellationToken.None);
        index.Set(Node(4), 9, CancellationToken.None);

        return index;
    }

    private static GraphOrderedIndex<long, long, int> Create(
        IComparer<int> keys
    ) => new(
        new GraphReference<long>(7),
        keys,
        NodeOrder(),
        EqualityComparer<NodeReference<long, long>>.Default,
        EqualityComparer<long>.Default);

    private static Comparer<NodeReference<long, long>> NodeOrder()
        => Comparer<NodeReference<long, long>>.Create(static (left, right) => left.Key.CompareTo(right.Key));

    private static NodeReference<long, long> Node(
        long key
    ) => new(new GraphReference<long>(7), key);
}
