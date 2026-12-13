namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphOrderedIndexSnapshotTests
{
    /// <summary>A seek must bind a complete native boundary and count before limiting the page.</summary>
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task ToPageAsync_StoredCompositeKey_SeeksAndCountsInSql(
        bool reverse,
        bool backward
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var trace = new IndexReadTrace();
        await using var fixture = await Fixture.CreateAsync(false, false, cancellationToken, trace);
        using var snapshot = await fixture.CompositeAsync(false, cancellationToken);
        var query = snapshot.Enumerate(reverse);
        var page = await query.ToPageAsync(new GraphPageRequest.Offset(2, 1), cancellationToken);
        var position = query.ImportPosition(page.After!.Export());
        var direction = backward
            ? SeekDirection.Backward
            : SeekDirection.Forward;

        trace.Reads.Clear();

        // Act
        var next = await query.ToPageAsync(new GraphPageRequest.Seek(position, direction, 2, true), cancellationToken);

        // Assert
        long[] expected = (reverse, backward) switch
        {
            (false, true) => [1, 3],
            (false, false) => [2, 4],
            (true, true) => [4, 2],
            (true, false) => [3, 1],
        };

        Assert.Equal(expected, next.Items.Select(item => item.Reference.Key));
        Assert.Equal(5, next.TotalCount);
        Assert.Contains(trace.Reads, sql => sql.Contains("COUNT(", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("LIMIT", trace.Reads[^1], StringComparison.Ordinal);
        Assert.DoesNotContain("OFFSET", trace.Reads[^1], StringComparison.Ordinal);
    }

    /// <summary>Counting a filtered stored generation does not materialize its entries.</summary>
    [Fact]
    public async Task CountAsync_NativeFilter_UsesSqlAggregate()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var trace = new IndexReadTrace();
        await using var fixture = await Fixture.CreateAsync(false, false, cancellationToken, trace);
        trace.Reads.Clear();

        // Act
        var count = await fixture
            .Snapshot
            .Find(10)
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(2, count);
        Assert.Contains("COUNT(", trace.Reads[^1], StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Crosses a nullable boundary and a duplicate sort key in either direction.</summary>
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task ToPageAsync_NullAndDuplicateKeys_MaintainsOrder(
        bool process,
        bool descending
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(process, descending, cancellationToken);
        var query = fixture.Snapshot.Enumerate(false);
        var first = await query.ToPageAsync(new GraphPageRequest.Offset(0, 1), cancellationToken);
        var direction = SeekDirection.Forward;
        var seen = new List<long>
        {
            Assert.Single(first.Items)
                .Reference.Key,
        };

        var position = first.After;

        // Act
        while (position is not null)
        {
            var next = await query.ToPageAsync(
                new GraphPageRequest.Seek(query.ImportPosition(position.Export()), direction, 1),
                cancellationToken);

            seen.AddRange(next.Items.Select(item => item.Reference.Key));
            position = next.After;

            if (seen.Count > fixture.Snapshot.Count)
            {
                throw new InvalidOperationException("The seek boundary did not advance.");
            }
        }

        // Assert
        long[] expected = descending
            ? [4, 2, 3, 1]
            : [1, 2, 3, 4];

        Assert.Equal(expected, seen);
    }
}
