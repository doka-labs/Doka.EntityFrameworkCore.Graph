namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphNodeIndexAccessLifecycleTests
{
    /// <summary>Ending a graph also retires fixed-only publications without requiring a synchronous owner.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EndAsync_DirectInstance_EndRetiresFixedOnlyIndexes(
        bool database
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var connection = new SqliteConnection("Data Source=:memory:;Foreign Keys=True");
        await connection.OpenAsync(cancellationToken);
        var options = new DbContextOptionsBuilder().UseSqlite(connection, provider => provider.UseGraphs())
            .Options;

        await using AccessContext context = database
            ? new FixedEndDatabaseContext(options)
            : new FixedEndProcessContext(options);

        await context.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        context.Add(new Instance { Id = 1 });
        context.Add(
            new Node
            {
                GraphId = 1,
                Id = 1,
                X = 3,
                Y = 4,
                Rank = 9,
                Active = true,
            });

        await context.SaveChangesAsync(cancellationToken);
        context.ChangeTracker.Clear();
        var graph = context
            .Graph<AccessGraph>()
            .InGraph(1);

        var kd = graph.KdIndex("spatial");
        var ordered = graph.OrderedIndex<long>("ordered");

        // WHY: End retires current publications; dispose these setup readers before checking physical cleanup.
        using (await kd.RefreshAsync(cancellationToken)) { }

        using (await ordered.RefreshAsync(cancellationToken)) { }

        var definition = GraphModelMapping.Get(context.Model, typeof(AccessGraph));

        // Act
        _ = await graph
            .Mutations()
            .Instance
            .EndAsync(cancellationToken);

        var kdFailure = await Record.ExceptionAsync(() => kd.OpenAsync(cancellationToken));
        var orderedFailure = await Record.ExceptionAsync(() => ordered.OpenAsync(cancellationToken));
        var remaining = new List<long>();

        foreach (var entity in definition.NodeIndexes.SelectMany(index => index.StorageEntities(context.Model)))
        {
            remaining.Add(
                await context
                    .Set<Dictionary<string, object>>(entity.Name)
                    .LongCountAsync(cancellationToken));
        }

        var nodes = await context
            .Set<Node>()
            .LongCountAsync(cancellationToken);

        var owners = await context
            .Set<Instance>()
            .LongCountAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.InvalidRequest,
            Assert.IsType<GraphQueryException>(kdFailure)
                .Reason);

        Assert.Equal(
            GraphQueryFailureReason.InvalidRequest,
            Assert.IsType<GraphQueryException>(orderedFailure)
                .Reason);

        Assert.All(remaining, count => Assert.Equal(0, count));
        Assert.Equal(0, nodes);
        Assert.Equal(0, owners);
        Assert.All(definition.NodeIndexes, index => Assert.Null(index.RevisionOwner));
        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    private abstract class FixedEndContext : AccessContext
    {
        protected FixedEndContext(
            DbContextOptions options
        ) : base(options) { }

        protected override GraphNodeIndexVisibility Visibility => GraphNodeIndexVisibility.Fixed;

        protected override void OnModelCreating(
            ModelBuilder modelBuilder
        )
        {
            base.OnModelCreating(modelBuilder);
            modelBuilder.HasGraph<AccessGraph>(graph => graph.Instances<Instance>(instance => instance.GraphOwned()));
        }
    }

    private sealed class FixedEndProcessContext : FixedEndContext
    {
        internal FixedEndProcessContext(
            DbContextOptions options
        ) : base(options) { }

        protected override GraphNodeIndexStorage Storage => GraphNodeIndexStorage.Process;
    }

    private sealed class FixedEndDatabaseContext : FixedEndContext
    {
        internal FixedEndDatabaseContext(
            DbContextOptions options
        ) : base(options) { }

        protected override GraphNodeIndexStorage Storage => GraphNodeIndexStorage.Database;
    }
}
