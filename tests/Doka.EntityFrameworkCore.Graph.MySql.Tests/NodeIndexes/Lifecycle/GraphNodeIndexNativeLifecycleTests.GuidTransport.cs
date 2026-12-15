namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNodeIndexNativeLifecycleTests
{
    private static readonly Guid s_controlGeneration = new("00000000-0000-0000-0000-00000000275c");
    private static readonly double[] s_singlePoint = [1];
    private static readonly object[] s_noBackslashMode = ["STRICT_TRANS_TABLES,NO_BACKSLASH_ESCAPES"];

    /// <summary>Covers both persisted index families on every explicitly selected native engine.</summary>
    public static TheoryData<string, string> GenerationCases
    {
        get
        {
            var result = new TheoryData<string, string>();
            var targets = MariaDbTarget.Selected();

            // WHY: Reuse each owned server while exercising both actual typed public read families.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                result.Add(targets[index].Alias, "spatial");
                result.Add(targets[index].Alias, "ordered");
            }

            return result;
        }
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>
    /// Internal binary generation identities remain exact across native publication and public reads.
    /// </summary>
    [Theory]
    [MemberData(nameof(GenerationCases))]
    public async Task OpenAsync_BinaryGeneration_ControlBytesSurviveNoBackslashEscapes(
        string target,
        string indexName
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => ConfigureIndexes(model, GraphNodeIndexStorage.Database, GraphNodeIndexVisibility.Fixed),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var observer = new GuidPreparationObserver();
        await using var context = database.CreateContext(interceptor: observer);
        var settings = new MySqlConnectionStringBuilder(
            context.Database.GetDbConnection()
                .ConnectionString)
        {
            NoBackslashEscapes = true,
            IgnorePrepare = false,
        };

        context.Database.SetConnectionString(settings.ConnectionString);
        await context.Database.OpenConnectionAsync(cancellationToken);
        await context.Database.ExecuteSqlRawAsync("SET SESSION sql_mode={0}", s_noBackslashMode, cancellationToken);
        context.Add(new NativeGraphInstance { Id = 7 });
        context.Add(
            new NativeNode
            {
                StorageId = 1,
                GraphId = 7,
                Id = 1,
                Enabled = true,
            });

        await context.SaveChangesAsync(cancellationToken);
        context.ChangeTracker.Clear();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var host = GraphBinding.Create(context, typeof(NativeDirectedGraph));
        var identity = new GraphReferenceBinding<long>(
            host.ReferenceDomain,
            7,
            host.ReferenceProvider.GetGraphReferenceComparison<long>(host.Descriptor));

        var binding = new GraphMutationBinding<long>(host, identity, null, explicitStructural: true, restricted: false);
        var index = binding.Descriptor.NodeIndexes.Single(candidate => candidate.Name == indexName);
        var row = new GraphNodeIndexStoredNode<long>(
            0,
            1,
            0,
            null,
            null,
            0,
            1,
            index.Kind is GraphNodeIndexKind.Kd
                ? [1]
                : [],
            index.Kind is GraphNodeIndexKind.Ordered
                ? [1L]
                : [],
            nodeRank: 1,
            minimumNodeRank: 1);

        var published = await GraphNodeIndexLifecycle.RunAsync(
            binding,
            index,
            async (session, _, currentCancellationToken) =>
            {
                var store = new GraphNodeIndexGenerationStore<long>(host, index, GraphInstanceKey.Of(7L), session);
                await store.WriteGenerationAsync(
                    s_controlGeneration,
                    0,
                    1,
                    new GraphNodeIndexStreams<GraphNodeIndexStoredNode<long>>([row]),
                    currentCancellationToken);

                return await store.TryPublishAsync(null, s_controlGeneration, currentCancellationToken);
            },
            cancellationToken);

        var graph = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7);

        long? key = null;
        Guid generation;

        // Act
        if (indexName is "ordered")
        {
            using var snapshot = await graph
                .OrderedIndex<long>(indexName)
                .OpenAsync(cancellationToken);

            generation = snapshot.Generation;
            key = (await snapshot.MinimumAsync(cancellationToken))?.Reference.Key;
        }
        else
        {
            using var snapshot = await graph
                .KdIndex(indexName)
                .OpenAsync(cancellationToken);

            generation = snapshot.Generation;

            // WHY: ReadAsync already carries this token; retain explicit cancellation for subsequent iterator demand.
            // ReSharper disable once RedundantWithCancellation
            await foreach (var match in snapshot
                .Nearest(s_singlePoint, 1)
                .ReadAsync(cancellationToken)
                .WithCancellation(cancellationToken)
                .ConfigureAwait(false))
            {
                key = match.Node.Key;
            }
        }

        // Assert
        Assert.True(published);
        Assert.Equal(s_controlGeneration, generation);
        Assert.Equal(1L, key);
        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.NotEmpty(observer.Prepared);
        Assert.All(observer.Prepared, Assert.True);
    }
}
