namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphSelectedClosureTests
{
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task ComposeGraph_RepeatedExistence_RequiresReusableResultStorage(
        string target,
        bool installed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model =>
            {
                Configure(model);

                if (installed)
                {
                    model.HasGraph<NativeDirectedGraph>(graph => graph.UseInstalledWorksets("ReusableSet"));
                }
            },
            false,
            false,
            cancellationToken);

        await using var context = database.CreateContext();
        await SeedStarAsync(context, 9, true, cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var pairs = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .ConnectionsFrom(_ => true)
            .Select(pair => new
            {
                Source = pair.Source.Key,
                Target = pair.Target.Key,
            });

        var nodes = context
            .Set<NativeNode>()
            .Where(node => node.GraphId == 7);

        GraphQuery<long> Compose() => nodes
            .ComposeGraph(
                pairs,
                (rows, paths) => rows
                    .Where(node => paths.Any(path => path.Source == node.Id)
                        && paths.Any(path => path.Target == node.Id))
                    .OrderBy(node => node.Id)
                    .Select(node => node.Id));

        using var observation = database.Probe.Observe();

        // Act
        GraphQuery<long>? query = null;
        var failure = Record.Exception(() => query = Compose());
        var page = query is null
            ? null
            : await query.ToListAsync(cancellationToken);

        // Assert
        if (!installed
            && !MariaDbTarget.Resolve(target)
                .IsMariaDb)
        {
            Assert.Equal(
                GraphQueryFailureReason.UnsupportedCombination,
                Assert.IsType<GraphQueryException>(failure)
                    .Reason);

            Assert.Empty(database.Probe.Commands);

            return;
        }

        Assert.Null(failure);
        Assert.Equal([2L, 3L, 4L], page);
    }

    [Theory]
    [MemberData(nameof(Targets))]
    public async Task ComposeGraph_DeepStar_PagesOnlyCompleteIndirectTargets(
        string target,
        bool restricted
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            false,
            false,
            cancellationToken);

        await using var context = database.CreateContext();
        await SeedStarAsync(context, 9, true, cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        if (restricted)
        {
            await context.Database.ExecuteSqlRawAsync(
                MariaDbTarget.Resolve(target)
                    .IsMariaDb
                    ? "SET SESSION max_recursive_iterations = 1"
                    : "SET SESSION cte_max_recursion_depth = 1",
                cancellationToken);
        }

        var pairs = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .ConnectionsFrom(node => node.Key == 1)
            .IncludingCyclicSelfPairs()
            .Select(pair => new
            {
                Target = pair.Target.Key,
                pair.IsDirect,
            });

        var targets = context
            .Set<NativeNode>()
            .AsNoTracking()
            .Where(node => node.GraphId == 7);

        // Act
        var count = await targets
            .ComposeGraph(
                pairs,
                (rows, paths) => rows.Where(node => paths.Any(path => !path.IsDirect && path.Target == node.Id)))
            .LongCountAsync(cancellationToken);

        var page = await targets
            .ComposeGraph(
                pairs,
                (rows, paths) => rows
                    .Join(
                        paths.Where(path => !path.IsDirect),
                        node => node.Id,
                        path => path.Target,
                        (node, path) => node.Id)
                    .OrderByDescending(key => key)
                    .Skip(1)
                    .Take(2))
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(9, count);
        Assert.Equal([10L, 9L], page);
    }
}
