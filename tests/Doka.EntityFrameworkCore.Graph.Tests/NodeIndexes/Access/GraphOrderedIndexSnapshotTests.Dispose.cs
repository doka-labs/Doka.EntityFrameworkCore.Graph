namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphOrderedIndexSnapshotTests
{
    /// <summary>Disposal rejects deferred terminals while an independent view retains the generation.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Dispose_Disposal_RejectsDeferredReadsWithoutInvalidatingAnotherView(
        bool process
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(process, false, cancellationToken);
        var host = GraphBinding.Create(fixture.Context, typeof(SnapshotGraph));
        var binding = new GraphNodeIndexBinding<int, long>(
            new GraphExecutionBinding<int>(host, fixture.Graph, null),
            "rank",
            GraphNodeIndexKind.Ordered,
            typeof(long?));

        using var other = fixture.Snapshot.Rebind(binding);
        var deferred = fixture.Snapshot.Enumerate(false);

        // Act
        fixture.Snapshot.Dispose();
        var navigation = await Record.ExceptionAsync(async () =>
            await fixture.Snapshot.MinimumAsync(cancellationToken));

        var terminal = await Record.ExceptionAsync(async () => await deferred.CountAsync(cancellationToken));
        var count = await other
            .Enumerate(false)
            .CountAsync(cancellationToken);

        // Assert
        Assert.IsType<ObjectDisposedException>(navigation);
        Assert.IsType<ObjectDisposedException>(terminal);
        Assert.Equal(4, count);
    }
}
