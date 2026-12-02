namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphMutationGroupTests
{
    /// <summary>Filters direct events through actual native collation and retains every operation's effect.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ExecuteAsync_DirectEffect_FiltersCountsAndProjectionUseNativeKeyDomains(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            NativeGraphDefinitions.ConfigureConverted,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using (var setup = database.CreateContext())
        {
            setup.Add(new NativeGraphInstance { Id = 7L });
            setup.AddRange(
                new NativeConvertedNode
                {
                    GraphId = 7L,
                    Id = new NativeCode("Caf\u00e9"),
                },
                new NativeConvertedNode
                {
                    GraphId = 7L,
                    Id = new NativeCode("Fin"),
                });

            await setup.SaveChangesAsync(cancellationToken);
        }

        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var writer = host
            .Graph<NativeConvertedGraph>()
            .InGraph(7L)
            .Mutations();

        var source = new NativeCode("CAFE");
        var destination = new NativeCode("FIN");
        long count = -1;
        List<NativeCode>? projected = null;
        var first = false;
        using var observation = database.Probe.Observe();

        // Act
        var receipt = await writer
            .WithDirectChanges()
            .ExecuteAsync(
                async (children, callbackCancellationToken) =>
                {
                    await children.AddEdgeAsync(source, destination, callbackCancellationToken);
                    await children
                        .Edge(source, destination)
                        .RemoveAsync(callbackCancellationToken);

                    await children.AddEdgeAsync(source, destination, callbackCancellationToken);
                },
                async (effects, callbackCancellationToken) =>
                {
                    var selected = effects.DirectEdges!.Where(change => change.Edge.Source == source
                        && change.Edge.Graph.Key == 7L);

                    count = await selected.LongCountAsync(callbackCancellationToken);
                    projected = await selected
                        .Where(change => change.Kind == GraphDirectEdgeChangeKind.Added)
                        .Select(change => change.Edge.Target)
                        .ToListAsync(callbackCancellationToken);

                    await using var reader = selected
                        .ReadBatchesAsync(1, callbackCancellationToken)
                        .GetAsyncEnumerator(callbackCancellationToken);

                    first = await reader.MoveNextAsync();
                },
                cancellationToken);

        var stored = await host
            .Set<NativeConvertedEdge>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(3L, receipt.CompletedOperationCount);
        Assert.Equal(3L, count);
        Assert.True(first);
        Assert.NotNull(projected);
        Assert.Equal(new[] { new NativeCode("Fin"), new NativeCode("Fin") }, projected);
        Assert.Equal(1, stored);
        Assert.Contains(
            database.Probe.Commands,
            command => command.Sql.Contains("COUNT(", StringComparison.Ordinal)
                && command.Sql.Contains("S0", StringComparison.Ordinal));

        Assert.Contains(
            database.Probe.Commands,
            command => command.Sql.Contains(
                    "EffectOperation",
                    StringComparison.Ordinal)
                && command.Sql.Contains("WHERE", StringComparison.Ordinal));

        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }
}
