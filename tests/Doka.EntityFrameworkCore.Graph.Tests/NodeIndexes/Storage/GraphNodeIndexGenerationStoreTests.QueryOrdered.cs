namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphNodeIndexGenerationStoreTests
{
    /// <summary>Orders duplicate keys in SQL with deterministic ordinals and graph scope parameters.</summary>
    [Fact]
    public async Task QueryOrdered_OrderedStorage_UsesNativeScalarsAndCompleteGenerationScope()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(cancellationToken);
        var descriptor = fixture.Binding.Descriptor.NodeIndexes.Single(candidate => candidate.Name == "ordered");
        var store = new GraphNodeIndexGenerationStore<long>(
            fixture.Binding,
            descriptor,
            GraphInstanceKey.Of(1),
            fixture.Session);

        var generation = Guid.NewGuid();
        await store.WriteGenerationAsync(
            generation,
            0,
            3,
            Rows(Ordered(0, 1, "b"), Ordered(1, 2, "a"), Ordered(2, 3, "b")),
            cancellationToken);

        // Act
        var query = store.QueryOrdered(generation, false);
        var forward = await query
            .Select(row => EF.Property<long>(row, "K0"))
            .ToArrayAsync(cancellationToken);

        var backward = await store
            .QueryOrdered(generation, true)
            .Select(row => EF.Property<long>(row, "K0"))
            .ToArrayAsync(cancellationToken);

        var sql = query.ToQueryString();

        // Assert
        Assert.Equal(new long[] { 2, 1, 3 }, forward);
        Assert.Equal(new long[] { 3, 1, 2 }, backward);
        Assert.Contains("ORDER BY", sql, StringComparison.Ordinal);
        Assert.Contains(".param set", sql, StringComparison.Ordinal);
    }
}
