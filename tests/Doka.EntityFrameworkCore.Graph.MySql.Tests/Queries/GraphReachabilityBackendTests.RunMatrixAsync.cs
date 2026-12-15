namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphReachabilityBackendTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Checks selected and reference routes against literal forward/reverse answers.</summary>
    /// <param name="target">The selected MariaDB target.</param>
    /// <param name="profile">The actual mapping and request prerequisites that determine route selection.</param>
    [Theory]
    [MemberData(nameof(RouteProfiles))]
    public async Task RunMatrixAsync_ActualSelectedRoutesAndDirectReference_ObeyTheSameLiteralRequestMatrix(
        string target,
        string profile
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        Action<ModelBuilder> configure = profile switch
        {
            "recursive-directed" or "temporary" => NativeGraphDefinitions.ConfigureScalar,
            "recursive-undirected" => GraphPathExecutionTests.ConfigureUndirected,
            "installed" => ConfigureInstalled,
            _ => throw new ArgumentOutOfRangeException(nameof(profile)),
        };

        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        if (profile == "installed")
        {
            await SeedInstalledAsync(database, cancellationToken);
        }
        else
        {
            await GraphPathExecutionTests.SeedSimpleAsync(
                database,
                profile == "recursive-undirected"
                    ? "undirected"
                    : "directed",
                cancellationToken);
        }

        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var installedScope = profile == "installed"
            ? context
                .Graph<NativeCompositeGraph>()
                .InGraph(new NativeScopeKey(1, 7))
                .Structural()
                .WithQueryOptions(new GraphQueryOptions { MaxExaminedTransitions = 1000 })
            : null;

        var scalarScope = profile switch
        {
            "recursive-directed" => context
                .Graph<NativeDirectedGraph>()
                .InGraph(7)
                .Structural(),
            "temporary" => context
                .Graph<NativeDirectedGraph>()
                .InGraph(7)
                .Structural()
                .WhereTraversalNodes(node => node.Key > 0),
            "recursive-undirected" => context
                .Graph<GraphPathExecutionTests.UndirectedPathGraph>()
                .InGraph(7)
                .Structural(),
            "installed" => null,
            _ => throw new ArgumentOutOfRangeException(nameof(profile)),
        };

        var installedPairs = s_directed
            .Select(pair => new Pair<NativeNodeKey>(
                CompositeNode(pair.From),
                CompositeNode(pair.To),
                pair.Forward,
                pair.Reverse))
            .ToArray();

        // Act
        var observations = installedScope is not null
            ? await RunMatrixAsync(database, installedScope, installedPairs, cancellationToken)
            : await RunMatrixAsync(
                database,
                scalarScope
                ?? throw new InvalidOperationException("A scalar route profile must have its actual scope."),
                profile == "recursive-undirected"
                    ? s_undirected
                    : s_directed,
                cancellationToken);

        // Assert
        Assert.NotEmpty(observations);

        // WHY: Assert each captured selected and reference observation against its literal request.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < observations.Count; index++)
        {
            var item = observations[index];
            Assert.Equal(item.Expected, item.Selected.Answer);
            Assert.Equal(item.Expected, item.Reference.Answer);
            AssertClosedReadersAndNoHosts(item.Selected);
            AssertClosedReadersAndNoHosts(item.Reference);
            Assert.DoesNotContain(item.Reference.Commands, IsRecursive);
            Assert.DoesNotContain(item.Reference.Commands, IsTemporaryCreate);
            Assert.DoesNotContain(item.Reference.Commands, IsInstalledWrite);

            if (item.RequiresTraversal)
            {
                var edgeTable = profile switch
                {
                    "recursive-undirected" => "PathOrientationEdges",
                    "installed" => "CompositeEdges",
                    _ => "NativeEdges",
                };

                Assert.Contains(
                    item.Reference.Commands,
                    command => command.Sql.Contains(edgeTable, StringComparison.Ordinal));

                AssertSelectedRoute(item.Selected.Commands, profile);
            }
        }

        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Equal(
            ConnectionState.Open,
            context.Database.GetDbConnection()
                .State);
    }
}
