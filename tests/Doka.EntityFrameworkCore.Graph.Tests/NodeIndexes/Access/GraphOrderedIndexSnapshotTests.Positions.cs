namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphOrderedIndexSnapshotTests
{
    /// <summary>Independent compatible descriptions can continue a page within the same captured generation.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ImportPosition_IndependentCompatibleQueries_AcceptExportedPositions(
        bool process
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(process, false, cancellationToken);
        var page = await fixture
            .Snapshot
            .Enumerate(false)
            .ToPageAsync(new GraphPageRequest.Offset(0, 2), cancellationToken);

        using var independent = fixture.Snapshot.Rebind(fixture.Binding());
        var query = independent.Enumerate(false);
        var encoded = Assert
            .IsType<GraphPagePosition>(page.After)
            .Export();

        // Act
        var position = query.ImportPosition(encoded);
        var next = await query.ToPageAsync(
            new GraphPageRequest.Seek(position, SeekDirection.Forward, 2),
            cancellationToken);

        // Assert
        Assert.Equal([3, 4], next.Items.Select(static row => row.Reference.Key));
    }

    /// <summary>Positions reject a different predicate, direction, or generation before reading index data.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ImportPosition_ChangedSelectionOrGeneration_RejectsPositions(
        bool process
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(process, false, cancellationToken);
        var page = await fixture
            .Snapshot
            .Enumerate(false)
            .ToPageAsync(new GraphPageRequest.Offset(0, 1), cancellationToken);

        var encoded = Assert
            .IsType<GraphPagePosition>(page.After)
            .Export();

        using var replacement = await fixture.EmptyAsync(process, cancellationToken);

        // Act
        // WHY: These synchronous callbacks finish before either captured owner leaves its using scope.
        // ReSharper disable once AccessToDisposedClosure
        var predicate = Record.Exception(() => fixture
            .Snapshot
            .Find(10)
            .ImportPosition(encoded));

        // WHY: This synchronous callback reads the snapshot before the fixture leaves its using scope.
        // ReSharper disable once AccessToDisposedClosure
        var reverse = Record.Exception(() => fixture
            .Snapshot
            .Enumerate(true)
            .ImportPosition(encoded));

        // WHY: This synchronous callback reads the replacement before it leaves its using scope.
        // ReSharper disable once AccessToDisposedClosure
        var generation = Record.Exception(() => replacement
            .Enumerate(false)
            .ImportPosition(encoded));

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.InvalidPosition,
            Assert.IsType<GraphQueryException>(predicate)
                .Reason);

        Assert.Equal(
            GraphQueryFailureReason.InvalidPosition,
            Assert.IsType<GraphQueryException>(reverse)
                .Reason);

        Assert.Equal(
            GraphQueryFailureReason.InvalidPosition,
            Assert.IsType<GraphQueryException>(generation)
                .Reason);
    }

    /// <summary>Equivalent lookup and closed-range semantics share one position binding.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ImportPosition_EqualKeyLookupAndClosedRange_SharePositions(
        bool process
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(process, false, cancellationToken);
        var page = await fixture
            .Snapshot
            .Find(10)
            .ToPageAsync(new GraphPageRequest.Offset(0, 1), cancellationToken);

        var encoded = Assert
            .IsType<GraphPagePosition>(page.After)
            .Export();

        var query = fixture.Snapshot.Range(10, true, 10, true, false);

        // Act
        var position = query.ImportPosition(encoded);
        var next = await query.ToPageAsync(
            new GraphPageRequest.Seek(position, SeekDirection.Forward, 1),
            cancellationToken);

        // Assert
        Assert.Equal(
            3,
            Assert.Single(next.Items)
                .Reference.Key);
    }
}
