namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphOrderedIndexSnapshotTests
{
    /// <summary>Uses lexicographic native predicates across nullable and string components.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ReadAsync_CompositeBounds_PreserveLexicographicOrder(
        bool process,
        bool descending
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(process, descending, cancellationToken);
        using var snapshot = await fixture.CompositeAsync(process, cancellationToken);
        var a = new CompositeKey(10, "a");
        var b = new CompositeKey(10, "b");

        // Act
        List<long> entries = [];

        // WHY: Keep demand cancellation explicit although ReadAsync already receives this same operation token.
        // ReSharper disable once RedundantWithCancellation
        await foreach (var entry in snapshot
            .Enumerate(false)
            .ReadAsync(cancellationToken)
            .WithCancellation(cancellationToken)
            .ConfigureAwait(false))
        {
            entries.Add(entry.Reference.Key);
        }

        var found = await snapshot
            .Find(a)
            .CountAsync(cancellationToken);

        var range = await snapshot
            .Range(
                descending
                    ? b
                    : a,
                true,
                descending
                    ? a
                    : b,
                true,
                false)
            .CountAsync(cancellationToken);

        var lower = await snapshot.LowerBoundAsync(a, cancellationToken);
        var upper = await snapshot.UpperBoundAsync(a, cancellationToken);
        var successor = await snapshot.SuccessorAsync(
            new NodeReference<int, long>(fixture.Graph, 3),
            cancellationToken);

        // Assert
        Assert.Equal<long>(
            descending
                ? [4, 2, 3, 5, 1]
                : [1, 3, 5, 2, 4],
            entries);

        Assert.Equal(2, found);
        Assert.Equal(3, range);
        Assert.Equal(3, lower?.Reference.Key);
        Assert.Equal(
            descending
                ? 1
                : 2,
            upper?.Reference.Key);

        Assert.Equal(5, successor?.Reference.Key);
    }

    /// <summary>Boundaries retain native value conversion instead of comparing raw CLR integer parameters.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ReadAsync_ConvertedSortValues_PreserveNativeOrderAndTypedResults(
        bool process,
        bool descending
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(process, descending, cancellationToken);
        using var snapshot = await fixture.ConvertedAsync(process, cancellationToken);

        // Act
        List<long> values = [];

        // WHY: Keep demand cancellation explicit although ReadAsync already receives this same operation token.
        // ReSharper disable once RedundantWithCancellation
        await foreach (var entry in snapshot
            .Enumerate(false)
            .ReadAsync(cancellationToken)
            .WithCancellation(cancellationToken)
            .ConfigureAwait(false))
        {
            values.Add(entry.SortKey);
        }

        var lower = await snapshot.LowerBoundAsync(10, cancellationToken);
        var upper = await snapshot.UpperBoundAsync(10, cancellationToken);
        var found = await snapshot
            .Find(10)
            .CountAsync(cancellationToken);

        var range = await snapshot
            .Range(
                descending
                    ? 2
                    : 1,
                true,
                descending
                    ? 1
                    : 2,
                true,
                false)
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal<long>(
            descending
                ? [2, 10, 1]
                : [1, 10, 2],
            values);

        Assert.Equal(10, lower?.SortKey);
        Assert.Equal(
            descending
                ? 1
                : 2,
            upper?.SortKey);

        Assert.Equal(1, found);
        Assert.Equal(3, range);
    }
}
