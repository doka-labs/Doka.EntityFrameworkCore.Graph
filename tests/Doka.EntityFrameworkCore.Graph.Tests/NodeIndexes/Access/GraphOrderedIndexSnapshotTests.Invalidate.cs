namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphOrderedIndexSnapshotTests
{
    /// <summary>Failed provisional publication invalidates every rebound view of that generation.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Invalidate_InvalidatedPublication_RejectsAllReboundReaders(
        bool process
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(process, false, cancellationToken);
        using var other = fixture.Snapshot.Rebind(fixture.Binding());
        var deferred = other.Enumerate(false);

        // Act
        fixture.Snapshot.Invalidate();
        var navigation = await Record.ExceptionAsync(async () =>
            await fixture.Snapshot.MinimumAsync(cancellationToken));

        var terminal = await Record.ExceptionAsync(async () => await deferred.CountAsync(cancellationToken));

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.InvalidRequest,
            Assert.IsType<GraphQueryException>(navigation)
                .Reason);

        Assert.Equal(
            GraphQueryFailureReason.InvalidRequest,
            Assert.IsType<GraphQueryException>(terminal)
                .Reason);
    }
}
