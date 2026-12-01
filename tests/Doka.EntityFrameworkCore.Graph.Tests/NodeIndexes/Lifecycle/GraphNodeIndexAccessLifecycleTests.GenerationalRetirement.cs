namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphNodeIndexAccessLifecycleTests
{
    /// <summary>Repeated synchronous saves retain only the active generation and genuinely retained readers.</summary>
    [Fact]
    public async Task SaveChangesAsync_RepeatedHost_SavesDoNotAccumulateUnretainedIndexGenerations()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(true, true, cancellationToken);
        using var oldKd = await fixture.Kd.RefreshAsync(cancellationToken);
        using var oldOrdered = await fixture.Ordered.RefreshAsync(cancellationToken);
        var descriptors = GraphBinding.Create(fixture.Context, typeof(AccessGraph))
            .Descriptor.NodeIndexes;

        var kdTable = descriptors.Single(index => index.Name == "spatial")
                .Tables
            ?? throw new InvalidOperationException("The spatial database tables are missing.");

        var orderedTable = descriptors.Single(index => index.Name == "ordered")
                .Tables
            ?? throw new InvalidOperationException("The ordered database tables are missing.");

        var node = await fixture
            .Context
            .Set<Node>()
            .SingleAsync(row => row.Id == 1, cancellationToken);

        List<(int Spatial, int Ordered)> observed = [];

        // Act
        // WHY: Real coordinated Host saves must not turn automatic maintenance into an unbounded archive.
        for (var index = 0; index < 20; index++)
        {
            node.X++;
            node.Rank++;
            await fixture.Context.SaveChangesAsync(cancellationToken);
            observed.Add(
                (
                    await GenerationCountAsync(fixture, kdTable, cancellationToken),
                    await GenerationCountAsync(fixture, orderedTable, cancellationToken)));
        }

        var oldKdKeys = await KdKeysAsync(oldKd, cancellationToken);
        var oldOrderedKeys = await OrderedKeysAsync(oldOrdered, cancellationToken);

        // WHY: Release reader pins before the next publication; outer using also protects earlier test failures.
        // ReSharper disable once DisposeOnUsingVariable
        oldKd.Dispose();

        // WHY: The old reader pin is released before the next publication; the using covers earlier failures.
        // ReSharper disable once DisposeOnUsingVariable
        oldOrdered.Dispose();
        var beforeNextPublication = (
            await GenerationCountAsync(fixture, kdTable, cancellationToken),
            await GenerationCountAsync(fixture, orderedTable, cancellationToken));

        node.X++;
        node.Rank++;
        await fixture.Context.SaveChangesAsync(cancellationToken);
        var afterRelease = (
            await GenerationCountAsync(fixture, kdTable, cancellationToken),
            await GenerationCountAsync(fixture, orderedTable, cancellationToken));

        var spatialRows = await fixture
            .Context
            .Set<Dictionary<string, object>>(kdTable.NodeEntityName)
            .CountAsync(cancellationToken);

        var orderedRows = await fixture
            .Context
            .Set<Dictionary<string, object>>(orderedTable.NodeEntityName)
            .CountAsync(cancellationToken);

        using var currentKd = await fixture.Kd.OpenAsync(cancellationToken);
        using var currentOrdered = await fixture.Ordered.OpenAsync(cancellationToken);
        var currentKdKeys = await KdKeysAsync(currentKd, cancellationToken);
        var currentOrderedKeys = await OrderedKeysAsync(currentOrdered, cancellationToken);

        // Assert
        Assert.All(observed, counts => Assert.Equal((2, 2), counts));
        Assert.Equal((2, 2), beforeNextPublication);
        Assert.Equal((1, 1), afterRelease);
        Assert.Equal(2, spatialRows);
        Assert.Equal(2, orderedRows);
        Assert.Equal(s_initialKd, oldKdKeys);
        Assert.Equal(s_initialOrdered, oldOrderedKeys);
        Assert.Equal(s_initialOrdered, currentKdKeys);
        Assert.Equal(s_initialOrdered, currentOrderedKeys);
        Assert.Same(fixture.Transaction, fixture.Context.Database.CurrentTransaction);
    }

    private static Task<int> GenerationCountAsync(
        Fixture fixture,
        GraphNodeIndexTables tables,
        CancellationToken cancellationToken
    ) => fixture
        .Context
        .Set<Dictionary<string, object>>(tables.GenerationEntityName)
        .CountAsync(cancellationToken);
}
