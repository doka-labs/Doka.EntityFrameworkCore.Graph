namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderMutationTests
{
    /// <summary>Changes selected typed fields without implicit Host saves or tracker synchronization.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task UpdateAsync_TypedDataMutations_PreserveOriginalStructureAndNoopVersions(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var writer = ProviderSeed.Writer(host);
        var created = await writer
            .WithData(ProviderGraph.EdgeData)
            .CreateEdgeAsync(new EdgeInput<long>(1, 2), new ProviderEdgeData("before"), cancellationToken);

        var data = writer
            .Edge(created)
            .WithData(ProviderGraph.EdgeData);

        // Act
        var changed = await data.UpdateAsync(change => change.Set(value => value.Label, "after"), cancellationToken);
        var version = await writer
            .Edge(created)
            .ReadVersionAsync(cancellationToken);

        var unchanged = await data.ReplaceAsync(new ProviderEdgeData("after"), cancellationToken);
        var same = await writer
            .Edge(created)
            .ReadVersionAsync(cancellationToken);

        var stored = await host
            .Edges
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphChangeOutcome.Changed, changed.Outcome);
        Assert.Equal(GraphChangeOutcome.Unchanged, unchanged.Outcome);
        Assert.Equal(version.Export(), same.Export());
        Assert.Equal(created.Key, stored.Id);
        Assert.Equal("after", stored.Label);
        Assert.Equal(1L, stored.Source);
        Assert.Equal(2L, stored.Target);
        Assert.Empty(host.ChangeTracker.Entries());
    }
}
