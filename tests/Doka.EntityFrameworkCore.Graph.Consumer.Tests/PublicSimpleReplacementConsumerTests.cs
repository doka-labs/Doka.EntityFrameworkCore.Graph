namespace Doka.Graph.Consumer.Tests;

/// <summary>Consumes both public simple-edge replacement extensions without product friend access.</summary>
public sealed class PublicSimpleReplacementConsumerTests
{
    private readonly ConsumerDatabaseFixture _fixture;

    public PublicSimpleReplacementConsumerTests(
        ConsumerDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Uses both typed receivers with the test cancellation signal on each selected server.</summary>
    public static TheoryData<string, bool> Replacements
    {
        get
        {
            var cases = new TheoryData<string, bool>();
            var targets = MariaDbTarget.Selected();

            for (var index = 0; index < targets.Count; index++)
            {
                cases.Add(targets[index].Alias, false);
                cases.Add(targets[index].Alias, true);
            }

            return cases;
        }
    }

    /// <summary>Replaces the persisted original, publishes the actual simple key and maintains productive
    /// adjacency.</summary>
    [Theory]
    [MemberData(nameof(Replacements))]
    public async Task SimpleReplacementExtensionsPreserveIdentityPayloadAndHostOwnership(
        string target,
        bool withData
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, token, initializeScim: false);
        await using var host =
            database.CreateContext<PublicSimpleReplacementContext>(options =>
                new PublicSimpleReplacementContext(options));

        await SeedAsync(host, token);
        await using var transaction = await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        var graph = host
            .Graph<PublicSimpleReplacementGraph>()
            .InGraph(7L)
            .Structural();

        var edge = graph
            .Mutations()
            .Edge(1L, 2L);

        var replacement = new EdgeInput<long>(1, 3);
        var values = new SimpleReplacementData("replacement-value");

        // Act
        GraphExchangeReceipt<long, long, SimpleEdgeKey<long>> receipt;

        if (withData)
        {
            var mutation = edge.WithData(PublicSimpleReplacementContext.EdgeData);
            receipt = await mutation.ReplaceWithAsync(replacement, values, token);
        }
        else
        {
            receipt = await edge.ReplaceWithAsync(replacement, token);
        }

        var stored = await host
            .Edges
            .AsNoTracking()
            .ToListAsync(token);

        var oldReachable = await graph.CanReachAsync(1L, 2L, token);
        var replacementReachable = await graph.CanReachAsync(1L, 3L, token);

        // Assert
        Assert.Equal(GraphChangeOutcome.Changed, receipt.Outcome);
        Assert.Equal(GraphAddOutcome.Added, receipt.ReplacementOutcome);
        Assert.Equal(new SimpleEdgeKey<long>(1, 2, EdgeKind.Directed), receipt.Previous.Key);
        Assert.Equal(new SimpleEdgeKey<long>(1, 3, EdgeKind.Directed), receipt.Current.Key);
        Assert.Equal(graph.Reference, receipt.Previous.Graph);
        Assert.Equal(graph.Reference, receipt.Current.Graph);
        Assert.Equal(1L, receipt.Previous.Source);
        Assert.Equal(2L, receipt.Previous.Target);
        Assert.Equal(1L, receipt.Current.Source);
        Assert.Equal(3L, receipt.Current.Target);
        var original = Assert.Single(stored);
        Assert.Equal(1L, original.Source);
        Assert.Equal(3L, original.Target);
        Assert.Equal(
            withData
                ? "replacement-value"
                : "destination-default",
            original.Label);

        Assert.False(oldReachable);
        Assert.True(replacementReachable);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    private static async Task SeedAsync(
        PublicSimpleReplacementContext host,
        CancellationToken token
    )
    {
        await host.Database.EnsureCreatedAsync(token);
        await using var transaction = await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        await host
            .Graph<PublicSimpleReplacementGraph>()
            .InGraph(7L)
            .Structural()
            .Maintenance()
            .RebuildAsync(token);

        host.Nodes.AddRange(
            new SimpleReplacementNode { Id = 1 },
            new SimpleReplacementNode { Id = 2 },
            new SimpleReplacementNode { Id = 3 });

        host.Edges.Add(
            new SimpleReplacementEdge
            {
                Source = 1,
                Target = 2,
                Label = "predecessor-value",
            });

        // WHY: Seed through the same public Host-save contract so the activated adjacency is current.
        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, token);
        await transaction.CommitAsync(token);
        host.ChangeTracker.Clear();
    }
}
