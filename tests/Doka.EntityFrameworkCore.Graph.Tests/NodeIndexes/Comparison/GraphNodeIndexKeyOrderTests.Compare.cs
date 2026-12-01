namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphNodeIndexKeyOrderTests
{
    /// <summary>Checks that repeated typed comparisons allocate neither boxed leaves nor component buffers.</summary>
    [Fact]
    public void Compare_TypedCompoundComparisons_DoNotAllocateComponentBuffers()
    {
        // Arrange
        using var connection = new SqliteConnection("Data Source=:memory:");
        using var context = Create(connection);
        var key = Key<CompoundKey>(
            context,
            [nameof(OrderRow.Group), nameof(OrderRow.Rank), nameof(OrderRow.Code)],
            [[nameof(CompoundKey.Group)], [nameof(CompoundKey.Rank)], [nameof(CompoundKey.Code)]]);

        var comparer = GraphNodeIndexKeyOrder.Create<CompoundKey>(key, false, GraphNodeIndexNullOrder.First, Sqlite);
        var left = new CompoundKey(1, 2, new SortCode(1));
        var right = new CompoundKey(1, 2, new SortCode(9));

        // WHY: Initialize generic comparer statics and the compiled delegate before measuring per-call allocations.
        for (var iteration = 0; iteration < 128; iteration++)
        {
            _ = comparer.Compare(left, right);
        }

        var before = GC.GetAllocatedBytesForCurrentThread();
        var checksum = 0;

        // Act
        for (var iteration = 0; iteration < 1024; iteration++)
        {
            checksum += comparer.Compare(left, right);
        }

        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        // Assert
        Assert.Equal(1024, checksum);
        Assert.Equal(0, allocated);
    }
}
