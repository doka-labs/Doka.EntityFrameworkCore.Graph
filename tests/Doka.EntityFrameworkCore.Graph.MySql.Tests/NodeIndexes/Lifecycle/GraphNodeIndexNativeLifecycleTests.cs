namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Qualifies index failure disposition on the actual native savepoint and Host-abort paths.</summary>
public sealed partial class GraphNodeIndexNativeLifecycleTests
{
    private readonly GraphDatabaseFixture _fixture;

    /// <summary>Uses the shared native engine while retaining an isolated database for each case.</summary>
    public GraphNodeIndexNativeLifecycleTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Combines each selected native engine with both transaction capability profiles.</summary>
    public static TheoryData<string, bool> Cases
    {
        get
        {
            var result = new TheoryData<string, bool>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve engine catalog order and qualify both paths without starting additional servers.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                result.Add(targets[index].Alias, false);
                result.Add(targets[index].Alias, true);
            }

            return result;
        }
    }

    /// <summary>Records real private writes when local rollback markers are unavailable.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task RunAsync_PrivateEffect_RequiresTruthfulRollbackDisposition(
        string target,
        bool savepoints
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using (var setup = database.CreateContext())
        {
            setup.Add(new NativeGraphInstance { Id = 7 });
            await setup.SaveChangesAsync(cancellationToken);
        }

        var options = new DbContextOptionsBuilder<NativeContext>();
        database.ConfigureOptions(
            options,
            pooling: false,
            reset: true,
            configureServices: savepoints
                ? null
                : static services => services.Replace(
                    ServiceDescriptor
                        .Scoped<IRelationalTransactionFactory, GraphMutationScopeTests.NoSavepointFactory>()));

        await using var context = new NativeContext(options.Options)
        {
            Configuration = Configure,
            EngineVersion = database.Target.ServerVersion,
        };

        database.TrackContext(context);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var host = GraphBinding.Create(context, typeof(NativeDirectedGraph));
        var identity = new GraphReferenceBinding<long>(
            host.ReferenceDomain,
            7,
            host.ReferenceProvider.GetGraphReferenceComparison<long>(host.Descriptor));

        var binding = new GraphMutationBinding<long>(host, identity, null, explicitStructural: true, restricted: false);
        var index = Assert.Single(binding.Descriptor.NodeIndexes);
        var failure = new InvalidOperationException("private publication failure");

        // Act
        var observed = await Record.ExceptionAsync(() => GraphNodeIndexLifecycle.RunAsync<long, bool>(
            binding,
            index,
            async (session, _, currentCancellationToken) =>
            {
                var store = new GraphNodeIndexGenerationStore<long>(host, index, GraphInstanceKey.Of(7L), session);
                await store.EnsureHeaderAsync(currentCancellationToken);

                throw failure;
            },
            cancellationToken));

        var remaining = await context
            .Set<Dictionary<string, object>>(index.Tables!.HeaderEntityName)
            .CountAsync(cancellationToken);

        var information = GraphFailures.Inspect(failure);
        var sameTransaction = ReferenceEquals(transaction, context.Database.CurrentTransaction);
        await transaction.RollbackAsync(cancellationToken);
        var afterRollback = await context
            .Set<Dictionary<string, object>>(index.Tables.HeaderEntityName)
            .CountAsync(cancellationToken);

        // Assert
        Assert.Same(failure, observed);
        Assert.Equal(
            savepoints
                ? 0
                : 1,
            remaining);

        Assert.Equal(
            savepoints
                ? GraphRollbackDisposition.ScopeRolledBackHostUsable
                : GraphRollbackDisposition.HostRollbackRequired,
            information?.Disposition);

        Assert.True(sameTransaction);
        Assert.Equal(0, afterRollback);
    }

    private static void Configure(
        ModelBuilder model
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        model.HasGraph<NativeDirectedGraph>(graph => graph.Nodes<NativeNode>(node => node.HasKdIndex(
            "spatial",
            index => index
                .UseStorage(GraphNodeIndexStorage.Database)
                .WithVisibility(GraphNodeIndexVisibility.Fixed)
                .Axis(row => row.Id))));
    }
}
