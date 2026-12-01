namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphOrderedIndexSnapshotTests
{
    /// <summary>Both storage forms treat inverted and excluded equal endpoints as empty intersections.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task CountAsync_EmptyIntersections_PreserveRangeSemantics(
        bool process,
        bool descending
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(process, descending, cancellationToken);

        // Act
        var inverted = await fixture
            .Snapshot
            .Range(
                descending
                    ? 10
                    : 20,
                true,
                descending
                    ? 20
                    : 10,
                true,
                false)
            .CountAsync(cancellationToken);

        var excluded = await fixture
            .Snapshot
            .Range(10, false, 10, true, false)
            .CountAsync(cancellationToken);

        var included = await fixture
            .Snapshot
            .Range(10, true, 10, true, false)
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(0, inverted);
        Assert.Equal(0, excluded);
        Assert.Equal(2, included);
    }
}
