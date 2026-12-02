namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostEdgeEffectTests
{
    /// <summary>Adds raw mapped-data projections only for explicitly requested native direct results.</summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task ExecuteAsync_OrdinaryHost_SaveDoesNotProjectRequestedOnlyRawDataCarriers(
        string target,
        bool adjacency
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, adjacency),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await SeedEdgeAsync(host, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var graph = host
            .Graph<HostEffectGraph>()
            .InGraph(7L)
            .Structural();

        if (adjacency)
        {
            await graph.RebuildAsync(cancellationToken);
        }

        using var observation = database.Probe.Observe();

        // Act
        await graph
            .Mutations()
            .ExecuteAsync(
                async (writer, signalCancellationToken) =>
                {
                    await writer
                        .Node(1L)
                        .AddUsingHostAsync(
                            async saveCancellationToken =>
                            {
                                var row = await host
                                    .Set<NativeEdge>()
                                    .SingleAsync(saveCancellationToken);

                                row.Payload = "ordinary";
                                await host.SaveGraphHostChangesAsync(
                                    host.SaveChangesAsync,
                                    saveCancellationToken);
                            },
                            signalCancellationToken);
                },
                cancellationToken);

        var ordinary = database.Probe.Commands
            .Count(command => GraphNativeSqlPatterns
                .DerivedAlias()
                .IsMatch(command.Sql));

        await graph
            .Mutations()
            .WithDirectChanges()
            .ExecuteAsync(
                async (writer, signalCancellationToken) =>
                {
                    await writer
                        .Node(1L)
                        .AddUsingHostAsync(
                            async saveCancellationToken =>
                            {
                                var row = await host
                                    .Set<NativeEdge>()
                                    .SingleAsync(saveCancellationToken);

                                row.Payload = "captured";
                                await host.SaveGraphHostChangesAsync(
                                    host.SaveChangesAsync,
                                    saveCancellationToken);
                            },
                            signalCancellationToken);
                },
                (effects, signalCancellationToken) => DirectEdges(effects)
                    .LongCountAsync(signalCancellationToken),
                cancellationToken);

        var requested = database.Probe.Commands
            .Count(command => GraphNativeSqlPatterns
                .DerivedAlias()
                .IsMatch(command.Sql));

        // Assert
        Assert.Equal(0, ordinary);
        Assert.True(requested > 0);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
