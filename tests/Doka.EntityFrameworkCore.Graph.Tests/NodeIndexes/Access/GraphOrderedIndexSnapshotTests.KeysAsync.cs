namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphOrderedIndexSnapshotTests
{
    /// <summary>Preserves duplicate keys, explicit null placement and complete reverse ordering.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task KeysAsync_Enumeration_FindAndRangePreserveConfiguredOrder(
        bool process,
        bool descending
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(process, descending, cancellationToken);
        long[] expected = descending
            ? [4, 2, 3, 1]
            : [1, 2, 3, 4];

        // Act
        var forward = await KeysAsync(fixture.Snapshot.Enumerate(false), cancellationToken);
        var reverse = await KeysAsync(fixture.Snapshot.Enumerate(true), cancellationToken);
        var found = await KeysAsync(fixture.Snapshot.Find(10), cancellationToken);
        var range = await KeysAsync(
            fixture.Snapshot.Range(
                descending
                    ? 20
                    : 10,
                true,
                descending
                    ? 10
                    : 20,
                false,
                false),
            cancellationToken);

        var nulls = await KeysAsync(fixture.Snapshot.Find(null), cancellationToken);

        // Assert
        Assert.Equal(expected, forward);
        Assert.Equal(expected.Reverse(), reverse);
        Assert.Equal<long>([2, 3], found);
        Assert.Equal<long>(
            descending
                ? [4]
                : [2, 3],
            range);

        Assert.Equal<long>([1], nulls);
        Assert.Empty(fixture.Context.ChangeTracker.Entries());
    }
}
