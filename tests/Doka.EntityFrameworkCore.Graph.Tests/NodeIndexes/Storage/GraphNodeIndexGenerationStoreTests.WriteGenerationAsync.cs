namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphNodeIndexGenerationStoreTests
{
    /// <summary>Preserves old generations and typed scalar converters without saving unrelated Host entries.</summary>
    [Fact]
    public async Task WriteGenerationAsync_Publication_PreservesOldGenerationAndDoesNotSaveHostChanges()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(cancellationToken);
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        fixture.Context.Add(
            new Node
            {
                GraphId = 1,
                Id = 99,
                X = 99,
                Label = "pending",
            });

        // Act
        await fixture.Store.WriteGenerationAsync(first, 0, 1, Rows(Point(0, 1, 2)), cancellationToken);
        var initialPublished = await fixture.Store.TryPublishAsync(null, first, cancellationToken);
        await fixture.Store.WriteGenerationAsync(second, 0, 1, Rows(Point(0, 1, 9)), cancellationToken);
        var replacementPublished = await fixture.Store.TryPublishAsync(first, second, cancellationToken);
        var active = await fixture.Store.ReadActiveAsync(cancellationToken);
        var oldNode = await fixture.Store.ReadNodeAsync(first, 0, cancellationToken);
        var newNode = await fixture.Store.ReadNodeAsync(second, 0, cancellationToken);
        var hostRows = await fixture
            .Context
            .Set<Node>()
            .CountAsync(cancellationToken);

        await using var command = fixture.Connection.CreateCommand();
        command.Transaction = (SqliteTransaction)fixture.Transaction.GetDbTransaction();
        command.CommandText = "SELECT K0 FROM StorageSpatial_Node WHERE Generation = $generation";
        command.Parameters.AddWithValue("$generation", first);
        var actualKeyBytes = await command.ExecuteScalarAsync(cancellationToken);

        // Assert
        Assert.True(initialPublished && replacementPublished);
        Assert.Equal(second, active!.Generation);
        Assert.Equal(2, oldNode!.Coordinates.Span[0]);
        Assert.Equal(9, newNode!.Coordinates.Span[0]);
        Assert.Equal(1, newNode.Key);
        Assert.Equal("n1", actualKeyBytes);
        Assert.Equal(0, hostRows);
        Assert.Single(fixture.Context.ChangeTracker.Entries());
        Assert.True(
            Assert.IsType<TestBoundary>(fixture.Session.MutationBoundary)
                .PrivateEffectCalls
            > 0);
    }

    /// <summary>Native transaction rollback removes staged rows and header publication together.</summary>
    [Fact]
    public async Task WriteGenerationAsync_HostRollback_RemovesGenerationAndPublication()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(cancellationToken);
        var generation = Guid.NewGuid();

        // Act
        await fixture.Store.WriteGenerationAsync(generation, 0, 1, Rows(Point(0, 1, 2)), cancellationToken);
        await fixture.Store.TryPublishAsync(null, generation, cancellationToken);
        await fixture.Session.DisposeAsync();
        await fixture.Transaction.RollbackAsync(cancellationToken);
        await fixture.Transaction.DisposeAsync();
        var headerRows = await fixture
            .Context
            .Set<Dictionary<string, object>>(fixture.Tables.HeaderEntityName)
            .CountAsync(cancellationToken);

        var generationRows = await fixture
            .Context
            .Set<Dictionary<string, object>>(fixture.Tables.GenerationEntityName)
            .CountAsync(cancellationToken);

        var nodes = await fixture
            .Context
            .Set<Dictionary<string, object>>(fixture.Tables.NodeEntityName)
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(0, headerRows);
        Assert.Equal(0, generationRows);
        Assert.Equal(0, nodes);
    }

    /// <summary>Stages a multi-batch generation without serializing it or tracking private rows.</summary>
    [Fact]
    public async Task WriteGenerationAsync_LargeInput_IsWrittenInBoundedNativeBatches()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(cancellationToken);
        var generation = Guid.NewGuid();
        var points = Enumerable
            .Range(0, 97)
            .Select(index => Point(index, index + 1, index))
            .ToArray();

        // Act
        await fixture.Store.WriteGenerationAsync(generation, 0, points.Length, Rows(points), cancellationToken);
        var published = await fixture.Store.TryPublishAsync(null, generation, cancellationToken);
        var active = await fixture.Store.ReadActiveAsync(cancellationToken);
        var final = await fixture.Store.ReadNodeAsync(generation, 96, cancellationToken);

        // Assert
        Assert.True(published);
        Assert.Equal(97, active!.Count);
        Assert.Equal(97, final!.Key);
        Assert.Empty(fixture.Context.ChangeTracker.Entries());
    }
}
