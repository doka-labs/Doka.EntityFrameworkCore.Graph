namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphOrderedIndexSnapshotTests
{
    /// <summary>Retirement is refused until every independent persistent reader releases its generation pin.</summary>
    [Fact]
    public async Task Rebind_PersistentPins_RemainUntilEveryViewIsDisposed()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(false, false, cancellationToken);
        var binding = fixture.Binding();
        var generation = fixture.Snapshot.Generation;
        Exception? retained;

        // Act
        using (fixture.Snapshot.Rebind(binding))
        {
            fixture.Snapshot.Dispose();
            retained = Record.Exception(() =>
                GraphNodeIndexReaderPins<int, long>.RequireQuiescent(binding, generation));
        }

        var released = Record.Exception(() =>
            GraphNodeIndexReaderPins<int, long>.RequireQuiescent(binding, generation));

        // Assert
        Assert.IsType<GraphQueryException>(retained);
        Assert.Null(released);
    }
}
