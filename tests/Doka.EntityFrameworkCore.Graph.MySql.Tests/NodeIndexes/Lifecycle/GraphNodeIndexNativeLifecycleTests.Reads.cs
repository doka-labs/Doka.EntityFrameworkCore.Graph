namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNodeIndexNativeLifecycleTests
{
    private static readonly double[] s_probePoint = [2.25];
    private static readonly long[] s_matchingKeys = [2, 3];
    private static readonly double[] s_boxLower = [258];
    private static readonly double[] s_boxUpper = [259];
    private static readonly long[] s_boxKeys = [258, 259];

    /// <summary>Qualifies every selected engine with both explicit storage and visibility forms.</summary>
    public static TheoryData<string, GraphNodeIndexStorage, GraphNodeIndexVisibility> IndexCases
    {
        get
        {
            var result = new TheoryData<string, GraphNodeIndexStorage, GraphNodeIndexVisibility>();
            var targets = MariaDbTarget.Selected();

            // WHY: Keep all four explicit configurations on the same shared server for each selected engine.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                result.Add(targets[index].Alias, GraphNodeIndexStorage.Process, GraphNodeIndexVisibility.Fixed);
                result.Add(targets[index].Alias, GraphNodeIndexStorage.Process, GraphNodeIndexVisibility.Synchronous);
                result.Add(targets[index].Alias, GraphNodeIndexStorage.Database, GraphNodeIndexVisibility.Fixed);
                result.Add(targets[index].Alias, GraphNodeIndexStorage.Database, GraphNodeIndexVisibility.Synchronous);
            }

            return result;
        }
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Executes public spatial and ordered queries through the actual native read platform.</summary>
    [Theory]
    [MemberData(nameof(IndexCases))]
    public async Task RefreshAsync_PublicIndexes_RefreshOpenAndSearchThroughNativeProvider(
        string target,
        GraphNodeIndexStorage storage,
        GraphNodeIndexVisibility visibility
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => ConfigureIndexes(model, storage, visibility),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        context.Add(new NativeGraphInstance { Id = 7 });
        var nodes = new NativeNode[259];

        // WHY: Exercise a larger native source stream and cross the private storage batch boundaries.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < nodes.Length; index++)
        {
            nodes[index] = new NativeNode
            {
                StorageId = index + 1,
                GraphId = 7,
                Id = index + 1,
                Enabled = true,
            };
        }

        context
            .Set<NativeNode>()
            .AddRange(nodes);

        await context.SaveGraphHostChangesAsync(context.SaveChangesAsync, cancellationToken);

        context.ChangeTracker.Clear();
        var graph = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7);

        var kd = graph.KdIndex("spatial");
        var ordered = graph.OrderedIndex<long>("ordered");

        // Act
        using var builtKd = await kd.RefreshAsync(cancellationToken);
        using var builtOrdered = await ordered.RefreshAsync(cancellationToken);
        using var spatial = await kd.OpenAsync(cancellationToken);
        using var sorted = await ordered.OpenAsync(cancellationToken);
        List<long> nearest = [];

        // WHY: ReadAsync already carries this token; retain explicit cancellation for subsequent iterator demand.
        // ReSharper disable once RedundantWithCancellation
        await foreach (var match in spatial
            .Nearest(s_probePoint, 2)
            .ReadAsync(cancellationToken)
            .WithCancellation(cancellationToken)
            .ConfigureAwait(false))
        {
            nearest.Add(match.Node.Key);
        }

        List<long> range = [];

        // WHY: ReadAsync already carries this token; retain explicit cancellation for subsequent iterator demand.
        // ReSharper disable once RedundantWithCancellation
        await foreach (var entry in sorted
            .Range(2L, true, 3L, true, reverse: false)
            .ReadAsync(cancellationToken)
            .WithCancellation(cancellationToken)
            .ConfigureAwait(false))
        {
            range.Add(entry.Reference.Key);
        }

        List<long> box = [];

        // WHY: ReadAsync already carries this token; retain explicit cancellation for subsequent iterator demand.
        // ReSharper disable once RedundantWithCancellation
        await foreach (var match in spatial
            .WithinRange(s_boxLower, s_boxUpper)
            .ReadAsync(cancellationToken)
            .WithCancellation(cancellationToken)
            .ConfigureAwait(false))
        {
            box.Add(match.Node.Key);
        }

        var minimum = await sorted.MinimumAsync(cancellationToken);
        var hostCount = await context
            .Set<NativeNode>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(nodes.Length, spatial.Count);
        Assert.Equal(nodes.Length, sorted.Count);
        Assert.Equal(s_matchingKeys, nearest);
        Assert.Equal(s_matchingKeys, range);
        Assert.Equal(s_boxKeys, box);
        Assert.Equal(1L, minimum?.Reference.Key);
        Assert.Equal(builtKd.Generation, spatial.Generation);
        Assert.Equal(builtOrdered.Generation, sorted.Generation);
        Assert.Equal(nodes.Length, hostCount);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    private static void ConfigureIndexes(
        ModelBuilder model,
        GraphNodeIndexStorage storage,
        GraphNodeIndexVisibility visibility
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        model.HasGraph<NativeDirectedGraph>(graph => graph.Nodes<NativeNode>(node => node
            .HasKdIndex(
                "spatial",
                index => index
                    .UseStorage(storage)
                    .WithVisibility(visibility)
                    .Axis(row => row.Id))
            .HasOrderedIndex<long>(
                "ordered",
                index => index
                    .UseStorage(storage)
                    .WithVisibility(visibility)
                    .Key(row => row.Id))));
    }
}
