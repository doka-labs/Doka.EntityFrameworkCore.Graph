namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphReachabilityBackendTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Checks wide frontiers, a deep cycle and an isolated node without a quadratic request matrix.</summary>
    /// <param name="target">The selected MariaDB target.</param>
    /// <param name="profile">The actual recursive, temporary or installed route.</param>
    [Theory]
    [MemberData(nameof(LargeProfiles))]
    public async Task WithQueryOptions_WideAndDeepLiteralGraphs_MatchSelectedAndReferenceRoutesWithBoundedHelpers(
        string target,
        string profile
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            profile == "installed"
                ? ConfigureInstalled
                : NativeGraphDefinitions.ConfigureScalar,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedLargeAsync(database, profile == "installed", cancellationToken);
        var explain = NativeSourceExplainObserver.Create();
        await using var context = database.CreateContext(interceptor: explain);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        Pair<long>[] pairs =
        [
            new(1, LastDeepNode, true, false),
            new(LastDeepNode, MergeNode, true, true),
            new(1, 9999, false, false),
            new(9999, 9999, true, true),
        ];

        // Act
        LargeObservation result;

        if (profile == "installed")
        {
            var scope = context
                .Graph<NativeCompositeGraph>()
                .InGraph(new NativeScopeKey(1, 7))
                .Structural()
                .WithQueryOptions(new GraphQueryOptions { MaxExaminedTransitions = 10000 });

            var composite = pairs
                .Select(pair => new Pair<NativeNodeKey>(
                    CompositeNode(pair.From),
                    CompositeNode(pair.To),
                    pair.Forward,
                    pair.Reverse))
                .ToArray();

            result = await RunLargeAsync(
                database,
                scope,
                composite,
                static key => long.Parse(key.Local, NumberStyles.None, CultureInfo.InvariantCulture),
                cancellationToken);
        }
        else
        {
            var scope = context
                .Graph<NativeDirectedGraph>()
                .InGraph(7)
                .Structural();

            if (profile == "temporary")
            {
                scope = scope.WhereTraversalNodes(node => node.Key > 0);
            }

            result = await RunLargeAsync(database, scope, pairs, static key => key, cancellationToken);
        }

        // Assert
        Assert.Equal(8, result.Matrix.Count);

        // WHY: Assert every selected and reference result against its paired literal matrix entry.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < result.Matrix.Count; index++)
        {
            var item = result.Matrix[index];
            Assert.Equal(item.Expected, item.Selected.Answer);
            Assert.Equal(item.Expected, item.Reference.Answer);
            AssertClosedReadersAndNoHosts(item.Selected);
            AssertClosedReadersAndNoHosts(item.Reference);

            if (item.RequiresTraversal)
            {
                AssertSelectedRoute(item.Selected.Commands, profile);
            }
        }

        Assert.Equal(66, result.PathHops);
        Assert.Equal(1, result.PathSteps[0].From);
        Assert.Equal(LastDeepNode, result.PathSteps[^1].To);

        for (var index = 0; index < result.PathSteps.Count; index++)
        {
            var step = result.PathSteps[index];
            Assert.True(IsLargeOriginal(step.From, step.To));
            Assert.Equal(
                index == 0
                    ? 1
                    : result.PathSteps[index - 1].To,
                step.From);
        }

        AssertClosedReadersAndNoHosts(result.PathRead);

        if (profile != "recursive-directed")
        {
            var frontierReads = result
                .Matrix
                .SelectMany(item => item.Selected.Commands)
                .Where(IsFrontierPortionRead)
                .ToArray();

            Assert.NotEmpty(frontierReads);
            Assert.All(frontierReads, command => Assert.InRange(PaginationValue(command, "LIMIT"), 1L, 128L));
            Assert.Contains(
                frontierReads,
                command => command.Parameters.Any(parameter => parameter.Value is long and > 128));
        }

        var originalPages = result
            .Matrix
            .SelectMany(item => item.Reference.Commands)
            .Where(IsOriginalLocatorPage)
            .ToArray();

        Assert.NotEmpty(originalPages);
        Assert.All(originalPages, command => Assert.InRange(PaginationValue(command, "LIMIT"), 1L, 128L));
        Assert.All(
            originalPages,
            command => Assert.DoesNotContain("OFFSET", command.Sql, StringComparison.OrdinalIgnoreCase));

        Assert.Contains(
            originalPages,
            command => command.Parameters.Any(parameter
                => parameter.Name.TrimStart('@') == "seek_l0"
                && parameter is { DbType: DbType.Int64, NativeType: "Int64", Value: 128000L }));

        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Same(transaction, context.Database.CurrentTransaction);

        // WHY: Native plans are diagnostics, not a hardware-dependent gate or an invented index-choice assertion.
        _output.WriteLine(
            JsonSerializer.Serialize(
                new
                {
                    Target = database.Target.Alias,
                    Profile = profile,
                    Nodes = 259,
                    Edges = 262,
                    KnownDistances = s_expectedString15646656450015005646419999None,
                    Explain = explain.Diagnostics,
                }));
    }
}
