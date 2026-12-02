namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostEdgeEffectTests
{
    /// <summary>Publishes an edge actually inserted in the same save that establishes its new Host node.</summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task ExecuteAsync_Same_SaveNodeAndEdgeCreationPublishOneActualAddedOriginal(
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
        await GraphLocalEdgeMutationTests.SeedAsync(host, cancellationToken);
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

        List<GraphDirectEdgeChange<long, long, SimpleEdgeKey<long>>>? output = null;

        // Act
        var receipt = await graph
            .Mutations()
            .WithDirectChanges()
            .ExecuteAsync(
                async (writer, signalCancellationToken) =>
                {
                    await writer
                        .Node(4L)
                        .AddUsingHostAsync(
                            async saveCancellationToken =>
                            {
                                host.Add(
                                    new NativeNode
                                    {
                                        GraphId = 7,
                                        Id = 4,
                                        Enabled = true,
                                    });

                                host.Add(
                                    new NativeEdge
                                    {
                                        GraphId = 7,
                                        FromId = 4,
                                        ToId = 1,
                                        Enabled = true,
                                        Payload = "created",
                                    });

                                await host.SaveGraphHostChangesAsync(
                                    host.SaveChangesAsync,
                                    saveCancellationToken);
                            },
                            signalCancellationToken);
                },
                async (effects, signalCancellationToken) => output = await DirectEdges(effects)
                    .ToListAsync(signalCancellationToken),
                cancellationToken);

        var actual = await host
            .Set<NativeEdge>()
            .Select(row => new
            {
                row.FromId,
                row.ToId,
                row.Payload,
            })
            .SingleAsync(cancellationToken);

        // Assert
        Assert.NotNull(output);
        var added = Assert.Single(output);
        Assert.Equal(GraphDirectEdgeChangeKind.Added, added.Kind);
        Assert.Equal(0, added.OperationIndex);
        Assert.Equal(4, added.Edge.Source);
        Assert.Equal(1, added.Edge.Target);
        Assert.Equal(4, actual.FromId);
        Assert.Equal(1, actual.ToId);
        Assert.Equal("created", actual.Payload);
        Assert.True(receipt.HasDirectChanges);
        Assert.Equal(1, receipt.CompletedOperationCount);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Publishes mapped native data changes while suppressing no-ops and unrelated business fields.</summary>
    [Theory]
    [MemberData(nameof(DataCases))]
    public async Task ExecuteAsync_HostDataClassification_PreservesNoopsAndUnselectedBusinessChanges(
        string target,
        bool adjacency,
        int mode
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

        List<GraphDirectEdgeChange<long, long, SimpleEdgeKey<long>>>? output = null;

        // Act
        var receipt = await graph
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

                                if (mode == 1)
                                {
                                    row.Payload = "after";
                                }
                                else if (mode == 2)
                                {
                                    row.TenantId = 99;
                                }
                                else
                                {
                                    host
                                        .Entry(row)
                                        .Property(edge => edge.Payload)
                                        .IsModified = true;
                                }

                                await host.SaveGraphHostChangesAsync(
                                    host.SaveChangesAsync,
                                    saveCancellationToken);
                            },
                            signalCancellationToken);
                },
                async (effects, signalCancellationToken) => output = await DirectEdges(effects)
                    .ToListAsync(signalCancellationToken),
                cancellationToken);

        var actual = await host
            .Set<NativeEdge>()
            .Select(row => new
            {
                row.Payload,
                row.TenantId,
            })
            .SingleAsync(cancellationToken);

        // Assert
        Assert.NotNull(output);
        Assert.Equal(mode == 1, receipt.HasDirectChanges);
        Assert.Equal(1, receipt.CompletedOperationCount);
        Assert.Equal(
            mode == 1
                ? "after"
                : "before",
            actual.Payload);

        Assert.Equal(
            mode == 2
                ? 99
                : 0,
            actual.TenantId);

        if (mode == 1)
        {
            var changed = Assert.Single(output);
            Assert.Equal(GraphDirectEdgeChangeKind.DataChanged, changed.Kind);
            Assert.Equal(0, changed.OperationIndex);
        }
        else
        {
            Assert.Empty(output);
        }

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Returns removed and added structures when Host persistence changes an original endpoint.</summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task ExecuteAsync_HostStructuralReplacement_PreservesPreviousAndCurrentReferences(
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

        List<GraphDirectEdgeChange<long, long, SimpleEdgeKey<long>>>? output = null;

        // Act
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

                                row.ToId = 3;
                                await host.SaveGraphHostChangesAsync(
                                    host.SaveChangesAsync,
                                    saveCancellationToken);
                            },
                            signalCancellationToken);
                },
                async (effects, signalCancellationToken) => output = await DirectEdges(effects)
                    .ToListAsync(signalCancellationToken),
                cancellationToken);

        var actual = await host
            .Set<NativeEdge>()
            .Select(row => row.ToId)
            .SingleAsync(cancellationToken);

        // Assert
        Assert.NotNull(output);
        Assert.Equal(2, output.Count);
        Assert.Equal(
            2,
            Assert.Single(output, effect => effect.Kind is GraphDirectEdgeChangeKind.Removed)
                .Edge.Target);

        Assert.Equal(
            3,
            Assert.Single(output, effect => effect.Kind is GraphDirectEdgeChangeKind.Added)
                .Edge.Target);

        Assert.All(output, effect => Assert.Equal(0, effect.OperationIndex));
        Assert.Equal(3, actual);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
