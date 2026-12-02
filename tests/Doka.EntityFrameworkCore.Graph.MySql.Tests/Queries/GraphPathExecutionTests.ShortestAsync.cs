namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphPathExecutionTests
{
    /// <summary>Checks simple-edge witnesses across graph kinds, reflexive routes and disconnection.</summary>
    /// <param name="target">The selected MariaDB profile.</param>
    /// <param name="profile">The declared directed, undirected or mixed graph mapping.</param>
    /// <param name="source">The required starting node.</param>
    /// <param name="destination">The required ending node.</param>
    /// <param name="minimumHops">The manual minimum, or minus one for proved disconnection.</param>
    /// <param name="shortest">Whether to invoke Shortest rather than admissible Find.</param>
    [Theory]
    [MemberData(nameof(SimpleCases))]
    public async Task ShortestAsync_SimplePaths_PreserveLiteralKindIdentityAndStoredOrientation(
        string target,
        string profile,
        long source,
        long destination,
        int minimumHops,
        bool shortest
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        Action<ModelBuilder> configure = profile switch
        {
            "directed" => NativeGraphDefinitions.ConfigureScalar,
            "undirected" => ConfigureUndirected,
            "mixed" => ConfigureMixed,
            _ => throw new ArgumentOutOfRangeException(nameof(profile)),
        };

        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedSimpleAsync(database, profile, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var scope = profile switch
        {
            "directed" => context
                .Graph<NativeDirectedGraph>()
                .InGraph(FixtureGraphId),
            "undirected" => context
                .Graph<UndirectedPathGraph>()
                .InGraph(FixtureGraphId),
            "mixed" => context
                .Graph<MixedPathGraph>()
                .InGraph(FixtureGraphId),
            _ => throw new ArgumentOutOfRangeException(nameof(profile)),
        };

        var query = scope
            .Structural()
            .PathsBetween(source, destination);

        using var observation = database.Probe.Observe();

        // Act
        var result = shortest
            ? await query.ShortestAsync(cancellationToken)
            : await query.FindAsync(cancellationToken);

        // Assert
        Assert.Equal(
            minimumHops < 0
                ? GraphPathOutcome.NoRoute
                : GraphPathOutcome.Found,
            result.Outcome);

        if (minimumHops < 0)
        {
            Assert.Null(result.Path);
        }
        else
        {
            var path = Assert.IsType<GraphPath<long, long, SimpleEdgeKey<long>>>(result.Path);

            if (shortest)
            {
                Assert.Equal(minimumHops, path.Count);
            }

            AssertSimpleWitness(path, source, destination, profile);
        }

        AssertReadOwnership(database, context, transaction);
    }

    /// <summary>Accepts any admissible parallel original while preserving its typed independent identity.</summary>
    /// <param name="target">The selected MariaDB profile.</param>
    /// <param name="source">The required starting node.</param>
    /// <param name="destination">The required ending node.</param>
    /// <param name="minimumHops">The manual minimum, or minus one for proved disconnection.</param>
    /// <param name="shortest">Whether to invoke Shortest rather than admissible Find.</param>
    [Theory]
    [MemberData(nameof(ParallelCases))]
    public async Task ShortestAsync_ParallelPaths_RetainIndependentTypedOriginalsWithoutFixingATieWinner(
        string target,
        long source,
        long destination,
        int minimumHops,
        bool shortest
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureParallel,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedParallelAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var query = context
            .Graph<ParallelPathGraph>()
            .InGraph(FixtureGraphId)
            .Structural()
            .PathsBetween(source, destination);

        using var observation = database.Probe.Observe();

        // Act
        var result = shortest
            ? await query.ShortestAsync(cancellationToken)
            : await query.FindAsync(cancellationToken);

        // Assert
        Assert.Equal(
            minimumHops < 0
                ? GraphPathOutcome.NoRoute
                : GraphPathOutcome.Found,
            result.Outcome);

        if (minimumHops < 0)
        {
            Assert.Null(result.Path);
        }
        else
        {
            var path = Assert.IsType<GraphPath<long, long, PathEdgeId>>(result.Path);
            Assert.Equal(source, path.Start.Key);
            Assert.Equal(destination, path.End.Key);

            if (shortest)
            {
                Assert.Equal(minimumHops, path.Count);
            }

            for (var index = 0; index < path.Count; index++)
            {
                var step = path[index];
                var original = Assert.Single(s_parallel, edge => edge.Id == step.Edge.Key);
                Assert.Equal(
                    index == 0
                        ? source
                        : path[index - 1].To.Key,
                    step.From.Key);

                Assert.Equal(original.From, step.From.Key);
                Assert.Equal(original.To, step.To.Key);
                Assert.Equal(original.From, step.Edge.Source);
                Assert.Equal(original.To, step.Edge.Target);
                Assert.Equal(FixtureGraphId, step.Edge.Graph.Key);
                Assert.Equal(EdgeKind.Directed, step.Edge.Kind);
                Assert.False(step.IsReversed);
            }
        }

        AssertReadOwnership(database, context, transaction);
    }

    /// <summary>Checks bounded source-local pagination and exact EOF without another transition allowance.</summary>
    /// <param name="target">The selected MariaDB profile.</param>
    /// <param name="reachable">Whether the sole exit from the last source is stored.</param>
    /// <param name="shortest">Whether to invoke Shortest rather than admissible Find.</param>
    [Theory]
    [MemberData(nameof(PagingCases))]
    public async Task ShortestAsync_FullOriginalPages_ContinueAcrossSourcesAndProveExactBudgetEof(
        string target,
        bool reachable,
        bool shortest
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigurePaged,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedPagedAsync(database, reachable, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var query = context
            .Graph<PagedPathGraph>()
            .InGraph(FixtureGraphId)
            .Structural()
            .WithQueryOptions(
                new GraphQueryOptions
                {
                    MaxExaminedTransitions = reachable
                        ? 257
                        : 256,
                })
            .PathsBetween(1, 9999);

        using var observation = database.Probe.Observe();

        // Act
        var result = shortest
            ? await query.ShortestAsync(cancellationToken)
            : await query.FindAsync(cancellationToken);

        var commands = database.Probe.Commands;

        // Assert
        Assert.Equal(
            reachable
                ? GraphPathOutcome.Found
                : GraphPathOutcome.NoRoute,
            result.Outcome);

        if (reachable)
        {
            var path = Assert.IsType<GraphPath<long, long, SimpleEdgeKey<long>>>(result.Path);
            Assert.Equal(2, path.Count);
            Assert.Equal(1, path.Start.Key);
            Assert.Equal(9999, path.End.Key);
            Assert.Equal(257, path[0].To.Key);
            Assert.Equal(new SimpleEdgeKey<long>(1, 257, EdgeKind.Directed), path[0].Edge.Key);
            Assert.Equal(new SimpleEdgeKey<long>(257, 9999, EdgeKind.Directed), path[1].Edge.Key);
            Assert.False(path[0].IsReversed);
            Assert.False(path[1].IsReversed);
        }
        else
        {
            Assert.Null(result.Path);
            Assert.Contains(
                commands,
                command => command.Sql.Contains("PathPageSecondEdges", StringComparison.Ordinal)
                    && command.Sql.Contains("EXISTS", StringComparison.OrdinalIgnoreCase)
                    && !command.Sql.Contains("OFFSET", StringComparison.OrdinalIgnoreCase)
                    && HasRootParameter(command)
                    && HasPhysicalSeek(command, 8000));
        }

        AssertBoundedOriginalPages(commands, "PathPageFirstEdges");
        AssertBoundedOriginalPages(commands, "PathPageSecondEdges");
        AssertReadOwnership(database, context, transaction);
    }
}
