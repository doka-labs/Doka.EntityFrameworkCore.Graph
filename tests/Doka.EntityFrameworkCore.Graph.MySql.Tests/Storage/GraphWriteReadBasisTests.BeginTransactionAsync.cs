namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphWriteReadBasisTests
{
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task BeginTransactionAsync_CachedWriterFactories_UseEachExecutingHostsNamedTenantAndEnabledFilters(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            hostFilters: true,
            configure: null,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using (var seed = database.CreateContext())
        {
            seed.Add(new NativeGraphInstance { Id = 7 });
            seed.AddRange(
                new NativeNode
                {
                    StorageId = 101,
                    GraphId = 7,
                    Id = 11,
                    TenantId = 1,
                    Enabled = true,
                },
                new NativeNode
                {
                    StorageId = 102,
                    GraphId = 7,
                    Id = 22,
                    TenantId = 2,
                    Enabled = true,
                },
                new NativeNode
                {
                    StorageId = 103,
                    GraphId = 7,
                    Id = 33,
                    TenantId = 1,
                    Enabled = false,
                });

            await seed.SaveChangesAsync(cancellationToken);
        }

        await using var first = database.CreateContext(tenant: 1);

        // WHY: EF keeps models in a size-limited memory cache that this assembly's tests share and skips storing a
        // model when it is full, so the shared model is passed explicitly instead of through that cache.
        await using var second = database.CreateContext(tenant: 2, model: first.Model);
        var contexts = new[] { first, second };
        List<long[]> results = [];
        using var observation = database.Probe.Observe();

        // Act
        foreach (var context in contexts)
        {
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
            var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
            var facts = new MySqlGraphMutationBoundary();
            await using var frame = await MySqlGraphMutationScope.OpenAsync(
                context
                    .Graph<NativeDirectedGraph>()
                    .InGraph(7)
                    .Binding,
                execution,
                facts,
                cancellationToken);

            var source = GraphModelMapping
                .Get(context.Model, typeof(NativeDirectedGraph))
                .Sources
                .Single(item =>
                    item.Kind is GraphSourceKind.Node);

            using var root = MySqlGraphWriterSourceQuery.BindScope(
                frame,
                source,
                GraphInstanceKey.Of(7L),
                MySqlGraphWriterLock.Share);

            List<long> ids = [];

            using (var rows = await root.ReadAsync(execution, 8, cancellationToken))
            {
                for (var index = 0; index < (rows?.Count ?? 0); index++)
                {
                    ids.Add((long)root.Value(rows![index], source.Metadata.FindProperty("Id")!)!);
                }
            }

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            results.Add(ids.ToArray());

            // WHY: Release root before the following parent proof/frame finalization (await
            // frame.CompleteAsync(cancellationToken);); otherwise retained child ownership changes the tested
            // completion/accounting boundary.
            // ReSharper disable once DisposeOnUsingVariable
            root.Dispose();
            await frame.CompleteAsync(cancellationToken);

            // WHY: The Act phase deliberately closes frame before await transaction.RollbackAsync(cancellationToken);
            // and the subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner
            // if the Act phase throws.
            // ReSharper disable once DisposeOnUsingVariable
            await frame.DisposeAsync();
            await transaction.RollbackAsync(cancellationToken);
        }

        // Assert
        Assert.Same(first.Model, second.Model);
        Assert.Equal(s_expectedLong11L, results[0]);
        Assert.Equal(s_expectedLong22L, results[1]);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(first.ChangeTracker.Entries());
        Assert.Empty(second.ChangeTracker.Entries());
    }
}
