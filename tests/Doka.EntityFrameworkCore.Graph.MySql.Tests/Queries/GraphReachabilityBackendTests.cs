namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Checks actual recursive, temporary and installed routes against independent literal expectations.</summary>
public sealed partial class GraphReachabilityBackendTests
{
    private const int WideLeaves = 192;
    private const long MergeNode = 500;
    private const long LastDeepNode = 564;

    private static readonly string[] s_expectedString15646656450015005646419999None =
        ["1->564:66", "564->500:1", "500->564:64", "1->9999:none"];

    private static readonly Pair<long>[] s_directed =
    [
        new(1, 4, true, false), new(4, 1, false, true), new(1, 6, false, false),
        new(6, 6, true, true), new(2, 5, true, false),
    ];

    private static readonly Pair<long>[] s_undirected =
    [
        new(3, 9, true, true), new(4, 9, true, true),
        new(8, 9, false, false), new(8, 8, true, true),
    ];

    private static readonly Guid s_joinedFirst = new("10000000-0000-0000-0000-000000000001");
    private static readonly Guid s_joinedMiddle = new("20000000-0000-0000-0000-000000000002");
    private static readonly Guid s_joinedLast = new("30000000-0000-0000-0000-000000000003");

    private readonly GraphDatabaseFixture _fixture;
    private readonly ITestOutputHelper _output;

    /// <summary>Uses the assembly-owned native database fixture without selecting another backend.</summary>
    /// <param name="fixture">The owner of isolated databases for selected MariaDB targets.</param>
    /// <param name="output">The diagnostic sink for actual parameterized native plans.</param>
    public GraphReachabilityBackendTests(
        GraphDatabaseFixture fixture,
        ITestOutputHelper output
    )
    {
        _fixture = fixture;
        _output = output;
    }

    /// <summary>Gets wide/deep cases for the three actual production routes.</summary>
    public static TheoryData<string, string> LargeProfiles => Profiles("recursive-directed", "temporary", "installed");

    /// <summary>Gets individually observable narrow-recursion exclusions.</summary>
    public static TheoryData<string, string> ExclusionProfiles => Profiles(
        "source-filter",
        "global-filter",
        "inheritance",
        "shared-table",
        "joined-endpoint",
        "work-cap",
        "state-cap",
        "self-rule");

    /// <summary>Gets four real route profiles; each case reuses one database for its literal request matrix.</summary>
    public static TheoryData<string, string> RouteProfiles
    {
        get
        {
            var data = new TheoryData<string, string>();
            var targets = MariaDbTarget.Selected();
            var profiles = new[] { "recursive-directed", "recursive-undirected", "temporary", "installed" };

            // WHY: Preserve the configured IReadOnlyList order without materializing another target sequence.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < targets.Count; targetIndex++)
            {
                foreach (var profile in profiles)
                {
                    data.Add(targets[targetIndex].Alias, profile);
                }
            }

            return data;
        }
    }

    /// <summary>Gets physically dangling and wrong-scope originals while preserving actual FK metadata.</summary>
    public static TheoryData<string, bool> IntegrityCases
    {
        get
        {
            var data = new TheoryData<string, bool>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the configured IReadOnlyList order without materializing another target sequence.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < targets.Count; targetIndex++)
            {
                data.Add(targets[targetIndex].Alias, false);
                data.Add(targets[targetIndex].Alias, true);
            }

            return data;
        }
    }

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

        var pairs = new Pair<long>[]
        {
            new(1, LastDeepNode, true, false),
            new(LastDeepNode, MergeNode, true, true),
            new(1, 9999, false, false),
            new(9999, 9999, true, true),
        };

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
                static key =>
                    long.Parse(key.Local, NumberStyles.None, CultureInfo.InvariantCulture),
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
                command => command.Parameters
                    .Any(parameter => parameter.Value is long and > 128));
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
            command => Assert.DoesNotContain(
                "OFFSET",
                command.Sql,
                StringComparison.OrdinalIgnoreCase));

        Assert.Contains(
            originalPages,
            command => command.Parameters.Any(parameter =>
                parameter.Name.TrimStart('@') == "seek_l0"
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

    /// <summary>Observes qualified workset execution for each actual narrow-recursion exclusion.</summary>
    /// <param name="target">The selected MariaDB target.</param>
    /// <param name="profile">The one mapping or request condition under inspection.</param>
    [Theory]
    [MemberData(nameof(ExclusionProfiles))]
    public async Task Structural_NativeRecursionExclusions_KeepARealWorksetRouteAndHonestNoIoInspection(
        string target,
        string profile
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        Action<ModelBuilder> configure = profile switch
        {
            "source-filter" => ConfigureSourceFilter,
            "inheritance" => ConfigureInheritance,
            "shared-table" => ConfigureSharedTable,
            "joined-endpoint" => ConfigureJoinedRoute,
            "self-rule" => ConfigureSelfRule,
            _ => NativeGraphDefinitions.ConfigureScalar,
        };

        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure,
            hostFilters: profile == "global-filter",
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedExclusionAsync(database, profile, cancellationToken);
        await using var context = database.CreateContext();

        // Act
        ExclusionObservation result;

        if (profile == "joined-endpoint")
        {
            var scope = context
                .Graph<NativeJoinedGraph>()
                .InGraph(7)
                .Structural();

            result = await RunExclusionAsync(
                database,
                scope,
                s_joinedFirst,
                s_joinedLast,
                s_joinedLast,
                s_joinedFirst,
                cancellationToken);
        }
        else
        {
            var scope = profile switch
            {
                "inheritance" => context
                    .Graph<InheritanceRouteGraph>()
                    .InGraph(7),
                "shared-table" => context
                    .Graph<SharedTableRouteGraph>()
                    .InGraph(7),
                "self-rule" => context
                    .Graph<SelfRuleRouteGraph>()
                    .InGraph(7),
                _ => context
                    .Graph<NativeDirectedGraph>()
                    .InGraph(7),
            };

            scope = scope.Structural();

            if (profile == "work-cap")
            {
                scope = scope.WithQueryOptions(new GraphQueryOptions { MaxExaminedTransitions = 10000 });
            }
            else if (profile == "state-cap")
            {
                scope = scope.WithQueryOptions(new GraphQueryOptions { MaxRetainedSearchStates = 10000 });
            }

            result = await RunExclusionAsync(
                database,
                scope,
                1,
                4,
                1,
                6,
                cancellationToken);
        }

        // Assert
        Assert.Equal(GraphSupportStatus.Conditional, result.Support.Status);
        Assert.Contains(result.Support.Requirements, requirement => requirement.Code == "TemporaryWorksetRequired");
        Assert.DoesNotContain(
            result.Support.Requirements,
            requirement => requirement.Code == "NativeRecursiveCompletenessRequired");

        Assert.Empty(result.InspectionCommands);
        Assert.Equal(ConnectionState.Closed, result.ConnectionBeforeExecution);
        Assert.True(result.Positive.Answer);
        Assert.False(result.Negative.Answer);
        AssertClosedReadersAndNoHosts(result.Positive);
        AssertClosedReadersAndNoHosts(result.Negative);
        AssertSelectedRoute(result.Positive.Commands, "temporary");
        AssertSelectedRoute(result.Negative.Commands, "temporary");
        Assert.True(result.HostTransactionPreserved);
        Assert.Empty(context.ChangeTracker.Entries());

        if (profile == "global-filter")
        {
            Assert.Contains(
                result.Positive.Commands,
                command =>
                    command.Sql.Contains("Enabled", StringComparison.Ordinal)
                    && command.Sql.Contains("TenantId", StringComparison.Ordinal));
        }
    }

    /// <summary>Retains an opaque expression as an unproved translation prerequisite without evaluating it.</summary>
    /// <param name="target">The selected MariaDB target.</param>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task InspectSupport_OpaqueAdmissionTranslation_IsConditionalAndInspectionInvokesNoUserCodeOrIo(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        var opaque = new OpaquePredicate();
        var query = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .WhereTraversalNodes(node => opaque.Allows(node.Key))
            .ReachabilityBetween(1, 4);

        using var observation = database.Probe.Observe();

        // Act
        var support = query.InspectSupport();

        // Assert
        Assert.Equal(GraphSupportStatus.Conditional, support.Status);
        Assert.Contains(support.Requirements, requirement => requirement.Code == "NativeQueryTranslationRequired");
        Assert.Equal(0, opaque.Calls);
        Assert.Empty(database.Probe.Commands);
        Assert.Equal(
            ConnectionState.Closed,
            context.Database.GetDbConnection()
                .State);

        Assert.Empty(context.ChangeTracker.Entries());
    }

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
                    command =>
                        command.Sql.Contains(edgeTable, StringComparison.Ordinal));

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

    /// <summary>Rejects native recursion truncation even when stored warning capacity is zero.</summary>
    /// <param name="target">The selected native MySQL or MariaDB target.</param>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ExecuteAsync_RecursiveTruncationWithZeroStoredWarningCapacity_NeverProducesAGraphAnswer(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await GraphDirectReadTests.SeedLiteralAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        var mariaDb = database.Target.IsMariaDb;
        await context.Database.ExecuteSqlRawAsync(
            mariaDb
                ? "SET SESSION max_recursive_iterations = 1"
                : "SET SESSION cte_max_recursion_depth = 1",
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync("SET SESSION max_error_count = 64", cancellationToken);
        const string? nativeProbe = """
            WITH RECURSIVE native_limit_probe(n) AS (SELECT 1
            UNION ALL
            SELECT n + 1
            FROM native_limit_probe
            WHERE n < 8)
            SELECT MAX(n)
            FROM native_limit_probe
            """;

        Exception? controlError = null;

        try
        {
            await GraphTemporaryWorksetTests.ScalarAsync(context, nativeProbe, cancellationToken);
        }
        catch (MySqlException error) when (!mariaDb && error.Number == 3636)
        {
            controlError = error;
        }

        var controlWarnings = mariaDb
            ? await ReadWarningCodesAsync(context, cancellationToken)
            : [];

        await context.Database.ExecuteSqlRawAsync("SET SESSION max_error_count = 0", cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var query = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .ReachabilityBetween(1, 4);

        using var observation = database.Probe.Observe();

        // Act
        var exactError = await Record.ExceptionAsync(async () => await query.ExecuteAsync(cancellationToken));
        var exploratoryError = await Record.ExceptionAsync(async () => await query.ExploreAsync(cancellationToken));
        var commands = database.Probe.Commands;

        // Assert
        if (mariaDb)
        {
            Assert.Contains(1931, controlWarnings);
            Assert.Null(controlError);
        }
        else
        {
            Assert.Equal(
                3636,
                Assert.IsType<MySqlException>(controlError)
                    .Number);
        }

        Assert.Equal(
            GraphQueryFailureReason.QualificationUndetermined,
            Assert.IsType<GraphQueryException>(exactError)
                .Reason);

        Assert.Equal(
            GraphQueryFailureReason.QualificationUndetermined,
            Assert.IsType<GraphQueryException>(exploratoryError)
                .Reason);

        Assert.Equal(2, commands.Count(IsRecursive));
        Assert.DoesNotContain(
            commands,
            command => command.Sql.Contains(
                "SHOW WARNINGS",
                StringComparison.OrdinalIgnoreCase));

        for (var index = 0; index < commands.Count; index++)
        {
            if (mariaDb && IsRecursive(commands[index]))
            {
                Assert.True(index + 1 < commands.Count);
                Assert.Equal(
                    "SELECT @@warning_count",
                    commands[index + 1]
                        .Sql
                        .Trim(),
                    ignoreCase: true);
            }
        }

        if (!mariaDb)
        {
            Assert.Equal(
                3636,
                Assert.IsType<MySqlException>(exactError.InnerException)
                    .Number);

            Assert.Equal(
                3636,
                Assert.IsType<MySqlException>(exploratoryError.InnerException)
                    .Number);
        }

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.All(commands, command => Assert.Equal(0, command.OpenReadersAtStart));
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    /// <summary>Checks physical corruption before an otherwise positive or negative boolean can escape.</summary>
    /// <param name="target">The selected MariaDB target.</param>
    /// <param name="wrongScope">Whether the dangling address exists only in another graph scope.</param>
    [Theory]
    [MemberData(nameof(IntegrityCases))]
    public async Task
        ReferenceReachabilityAsync_RealDanglingAndWrongScopeOriginals_FailIntegrityDespiteIntactFkMetadata(
            string target,
            bool wrongScope
        )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await GraphDirectReadTests.SeedLiteralAsync(database, cancellationToken);
        var nativeForeignKeys = await AddCorruptOriginalAsync(database, wrongScope, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var scope = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural();

        var destination = wrongScope
            ? 6L
            : 4L;

        var request = scope.CreateRequest(GraphStructuralOperation.Reachability, 1, destination, false);
        var executor = (MySqlGraphQueryExecutor)request.Binding.ResolveExecutor();
        using var observation = database.Probe.Observe();

        // Act
        var referenceError = await Record.ExceptionAsync(async () =>
            await executor.ReferenceReachabilityAsync(request, cancellationToken));

        var selectedError = await Record.ExceptionAsync(async () => await scope
            .ReachabilityBetween(1, destination)
            .ExecuteAsync(cancellationToken));

        var commands = database.Probe.Commands;

        // Assert
        Assert.True(nativeForeignKeys >= 2);
        Assert.NotEmpty(context.Model.FindEntityType(typeof(NativeEdge))!.GetForeignKeys());
        Assert.Equal(
            GraphQueryFailureReason.EndpointIntegrityViolation,
            Assert.IsType<GraphQueryException>(referenceError)
                .Reason);

        Assert.Equal(
            GraphQueryFailureReason.EndpointIntegrityViolation,
            Assert.IsType<GraphQueryException>(selectedError)
                .Reason);

        Assert.Contains(commands, IsRecursive);
        Assert.DoesNotContain(commands, IsTemporaryCreate);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.All(commands, command => Assert.Equal(0, command.OpenReadersAtStart));
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    private static async Task<IReadOnlyList<MatrixObservation>> RunMatrixAsync<TGraphKey, TNodeKey, TEdgeKey>(
        NativeDatabase database,
        GraphScope<TGraphKey, TNodeKey, TEdgeKey> scope,
        IReadOnlyList<Pair<TNodeKey>> pairs,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        var observations = new List<MatrixObservation>();

        // WHY: Generate both traversal directions for each ordered request pair before advancing the pair list.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var pairIndex = 0; pairIndex < pairs.Count; pairIndex++)
        {
            var pair = pairs[pairIndex];

            foreach (var direction in new[] { GraphTraversalDirection.Forward, GraphTraversalDirection.Reverse })
            {
                var request = scope.CreateRequest(
                    GraphStructuralOperation.Reachability,
                    pair.From,
                    pair.To,
                    false,
                    direction);

                var executor = (MySqlGraphQueryExecutor)request.Binding.ResolveExecutor();
                ReadObservation selected;

                using (database.Probe.Observe())
                {
                    var answer = direction is GraphTraversalDirection.Forward
                        ? await scope
                            .ReachabilityBetween(pair.From, pair.To)
                            .ExecuteAsync(cancellationToken)
                        : await executor.ReachabilityAsync(request, cancellationToken);

                    selected = Capture(database, answer);
                }

                ReadObservation reference;

                using (database.Probe.Observe())
                {
                    var answer = await executor.ReferenceReachabilityAsync(request, cancellationToken);
                    reference = Capture(database, answer);
                }

                observations.Add(
                    new MatrixObservation(
                        direction is GraphTraversalDirection.Forward
                            ? pair.Forward
                            : pair.Reverse,
                        !EqualityComparer<TNodeKey>.Default.Equals(pair.From, pair.To),
                        selected,
                        reference));
            }
        }

        return observations;
    }

    private static ReadObservation Capture(
        NativeDatabase database,
        bool answer
    ) => new(
        answer,
        database.Probe.Commands,
        database.Probe.HostConstructions,
        database.Probe.HostMaterializations,
        database.Probe.OpenReaders);

    private static void AssertClosedReadersAndNoHosts(
        ReadObservation observation
    )
    {
        Assert.Equal(0, observation.HostConstructions);
        Assert.Equal(0, observation.HostMaterializations);
        Assert.Equal(0, observation.OpenReaders);
        Assert.All(observation.Commands, command => Assert.Equal(0, command.OpenReadersAtStart));
    }

    private static void AssertSelectedRoute(
        IReadOnlyList<NativeCommandObservation> commands,
        string profile
    )
    {
        if (profile.StartsWith("recursive-", StringComparison.Ordinal))
        {
            Assert.Contains(commands, IsRecursive);
            Assert.DoesNotContain(commands, IsTemporaryCreate);
            Assert.DoesNotContain(commands, IsInstalledWrite);
        }
        else if (profile == "temporary")
        {
            Assert.DoesNotContain(commands, IsRecursive);
            Assert.Contains(commands, IsTemporaryCreate);
            Assert.Contains(
                commands,
                command => command
                    .Sql
                    .TrimStart()
                    .StartsWith("DROP TEMPORARY TABLE ", StringComparison.OrdinalIgnoreCase));

            Assert.DoesNotContain(commands, IsInstalledWrite);
        }
        else
        {
            Assert.DoesNotContain(commands, IsRecursive);
            Assert.DoesNotContain(commands, IsTemporaryCreate);
            Assert.Contains(
                commands,
                command => command
                    .Sql
                    .TrimStart()
                    .StartsWith("INSERT INTO `NativeWorkOwner`", StringComparison.OrdinalIgnoreCase));

            Assert.Contains(
                commands,
                command => command
                    .Sql
                    .TrimStart()
                    .StartsWith("DELETE FROM `NativeWorkOwner`", StringComparison.OrdinalIgnoreCase));

            Assert.All(commands.Where(IsInstalledWrite), command => Assert.True(command.HasTransaction));
        }
    }

    private static bool IsRecursive(
        NativeCommandObservation command
    ) => command
        .Sql
        .TrimStart()
        .StartsWith("WITH RECURSIVE ", StringComparison.OrdinalIgnoreCase);

    private static bool IsTemporaryCreate(
        NativeCommandObservation command
    ) => command
        .Sql
        .TrimStart()
        .StartsWith("CREATE TEMPORARY TABLE ", StringComparison.OrdinalIgnoreCase);

    private static bool IsInstalledWrite(
        NativeCommandObservation command
    ) => Regex.IsMatch(
        command.Sql,
        @"\A\s*(INSERT INTO|UPDATE|DELETE FROM)\s+`NativeWork",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static void ConfigureInstalled(
        ModelBuilder model
    )
    {
        NativeGraphDefinitions.ConfigureInstalledComposite(model);
        model.HasGraph<NativeCompositeGraph>(graph => graph.AllowSelfEdges());
    }

    private static NativeNodeKey CompositeNode(
        long node
    ) => new(2, node.ToString(CultureInfo.InvariantCulture));

    private static async Task SeedInstalledAsync(
        NativeDatabase database,
        CancellationToken cancellationToken
    )
    {
        await using var seed = database.CreateContext();
        seed.Add(
            new NativeCompositeInstance
            {
                Tenant = 1,
                Graph = 7,
            });

        for (var node = 1; node <= 6; node++)
        {
            seed.Add(
                new NativeCompositeNode
                {
                    Tenant = 1,
                    Graph = 7,
                    Kind = 2,
                    Local = node.ToString(CultureInfo.InvariantCulture),
                });
        }

        var originals = GraphDirectReadTests.LiteralEdges;

        // WHY: Seed the supplied original edge list in its declared fixture order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < originals.Count; index++)
        {
            var original = originals[index];
            seed.Add(
                new NativeCompositeEdge
                {
                    Tenant = 1,
                    Graph = 7,
                    FromKind = 2,
                    FromLocal = original.From.ToString(CultureInfo.InvariantCulture),
                    ToKind = 2,
                    ToLocal = original.To.ToString(CultureInfo.InvariantCulture),
                });
        }

        await seed.SaveChangesAsync(cancellationToken);
    }

    private static async Task<int[]> ReadWarningCodesAsync(
        NativeContext context,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.CommandText = "SHOW WARNINGS";
        command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var codes = new List<int>();

        while (await reader.ReadAsync(cancellationToken))
        {
            codes.Add(reader.GetInt32(1));
        }

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        return codes.ToArray();
    }

    private static async Task<long> AddCorruptOriginalAsync(
        NativeDatabase database,
        bool wrongScope,
        CancellationToken cancellationToken
    )
    {
        await using var setup = database.CreateContext();

        if (wrongScope)
        {
            setup.Add(new NativeGraphInstance { Id = 8 });
            setup.Add(
                new NativeNode
                {
                    GraphId = 8,
                    Id = 999,
                });

            await setup.SaveChangesAsync(cancellationToken);
        }

        await setup.Database.OpenConnectionAsync(cancellationToken);
        var constraints = Convert.ToInt64(
            await GraphTemporaryWorksetTests.ScalarAsync(
                setup,
                """
                SELECT COUNT(*)
                FROM information_schema.REFERENTIAL_CONSTRAINTS
                WHERE CONSTRAINT_SCHEMA = DATABASE() AND TABLE_NAME = 'NativeEdges'
                """,
                cancellationToken),
            CultureInfo.InvariantCulture);

        // WHY: Keep both actual scoped FKs and metadata intact while simulating previously corrupted host data.
        // Re-enabling checks before graph execution prevents this fixture from depending on disabled read-time guards.
        await setup.Database.ExecuteSqlRawAsync("SET SESSION foreign_key_checks = 0", cancellationToken);

        try
        {
            await setup.Database.ExecuteSqlRawAsync(
                """INSERT INTO `NativeEdges` (`GraphId`,`FromId`,`ToId`,`TenantId`,`Enabled`) VALUES (7,1,999,0,1)""",
                cancellationToken);
        }
        finally
        {
            await setup.Database.ExecuteSqlRawAsync("SET SESSION foreign_key_checks = 1", CancellationToken.None);
        }

        return constraints;
    }

    private static TheoryData<string, string> Profiles(
        params string[] profiles
    )
    {
        var data = new TheoryData<string, string>();
        var targets = MariaDbTarget.Selected();

        // WHY: Selected targets are already an indexable ordered list.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var targetIndex = 0; targetIndex < targets.Count; targetIndex++)
        {
            foreach (var profile in profiles)
            {
                data.Add(targets[targetIndex].Alias, profile);
            }
        }

        return data;
    }

    private static async Task<LargeObservation> RunLargeAsync<TGraphKey, TNodeKey, TEdgeKey>(
        NativeDatabase database,
        GraphScope<TGraphKey, TNodeKey, TEdgeKey> scope,
        IReadOnlyList<Pair<TNodeKey>> pairs,
        Func<TNodeKey, long> ordinal,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        var matrix = await RunMatrixAsync(database, scope, pairs, cancellationToken);
        using var observation = database.Probe.Observe();
        var result = await scope
            .PathsBetween(pairs[0].From, pairs[0].To)
            .ShortestAsync(cancellationToken);

        var read = Capture(database, result.Outcome is GraphPathOutcome.Found);
        var path = result.Path;
        var steps = new (long From, long To)[path?.Count ?? 0];

        if (path is not null)
        {
            for (var index = 0; index < steps.Length; index++)
            {
                var step = path[index];
                steps[index] = (ordinal(step.From.Key), ordinal(step.To.Key));
            }
        }

        return new LargeObservation(matrix, path?.Count ?? -1, steps, read);
    }

    private static bool IsLargeOriginal(
        long from,
        long to
    ) => (from == 1 && to is >= 2 and <= WideLeaves + 1)
        || (from is WideLeaves or WideLeaves + 1 && to == MergeNode)
        || (from == 2 && to == 3)
        || (from == 3 && to == 2)
        || (from is >= MergeNode and < LastDeepNode && to == from + 1)
        || (from == LastDeepNode && to == MergeNode)
        || (from == MergeNode && to == MergeNode);

    private static (long From, long To)[] LargeOriginals()
    {
        var edges = new List<(long From, long To)>();

        for (var leaf = 2; leaf <= WideLeaves + 1; leaf++)
        {
            edges.Add((1, leaf));
        }

        edges.Add((WideLeaves, MergeNode));
        edges.Add((WideLeaves + 1, MergeNode));
        edges.Add((2, 3));
        edges.Add((3, 2));

        for (var node = MergeNode; node < LastDeepNode; node++)
        {
            edges.Add((node, node + 1));
        }

        edges.Add((LastDeepNode, MergeNode));
        edges.Add((MergeNode, MergeNode));

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        return edges.ToArray();
    }

    private static async Task SeedLargeAsync(
        NativeDatabase database,
        bool installed,
        CancellationToken cancellationToken
    )
    {
        await using var seed = database.CreateContext();
        var nodes = Enumerable
            .Range(1, WideLeaves + 1)
            .Select(value => (long)value)
            .Concat(
                Enumerable
                    .Range((int)MergeNode, (int)(LastDeepNode - MergeNode + 1))
                    .Select(value => (long)value))
            .Append(9999L)
            .ToArray();

        var originals = LargeOriginals();

        if (installed)
        {
            seed.Add(
                new NativeCompositeInstance
                {
                    Tenant = 1,
                    Graph = 7,
                });

            foreach (var node in nodes)
            {
                seed.Add(
                    new NativeCompositeNode
                    {
                        Tenant = 1,
                        Graph = 7,
                        Kind = 2,
                        Local = node.ToString(CultureInfo.InvariantCulture),
                    });
            }

            for (var index = 0; index < originals.Length; index++)
            {
                var original = originals[index];
                seed.Add(
                    new NativeCompositeEdge
                    {
                        StorageId = (index + 1) * 1000L,
                        Tenant = 1,
                        Graph = 7,
                        FromKind = 2,
                        FromLocal = original.From.ToString(CultureInfo.InvariantCulture),
                        ToKind = 2,
                        ToLocal = original.To.ToString(CultureInfo.InvariantCulture),
                    });
            }
        }
        else
        {
            seed.Add(new NativeGraphInstance { Id = 7 });

            foreach (var node in nodes)
            {
                seed.Add(
                    new NativeNode
                    {
                        GraphId = 7,
                        Id = node,
                        Enabled = true,
                    });
            }

            for (var index = 0; index < originals.Length; index++)
            {
                var original = originals[index];
                seed.Add(
                    new NativeEdge
                    {
                        StorageId = (index + 1) * 1000L,
                        GraphId = 7,
                        FromId = original.From,
                        ToId = original.To,
                        Enabled = true,
                    });
            }
        }

        await seed.SaveChangesAsync(cancellationToken);
    }

    private static bool IsFrontierPortionRead(
        NativeCommandObservation command
    ) => command.Sql.Contains("`Sequence`", StringComparison.Ordinal)
        && command.Sql.Contains("LIMIT", StringComparison.OrdinalIgnoreCase)
        && (command.Sql.Contains("`NativeWorkCurrent`", StringComparison.Ordinal)
            || command.Sql.Contains("`NativeWorkNext`", StringComparison.Ordinal)
            || command.Sql.Contains("`doka_g_", StringComparison.Ordinal))
        && !command.Sql.Contains("`NativeEdges`", StringComparison.Ordinal)
        && !command.Sql.Contains("`CompositeEdges`", StringComparison.Ordinal);

    private static bool IsOriginalLocatorPage(
        NativeCommandObservation command
    ) => Regex.IsMatch(
        command.Sql,
        @"\ASELECT\s+`[^`]+`\.`StorageId`\s+FROM\s+`(?:NativeEdges|CompositeEdges)`",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    private static long PaginationValue(
        NativeCommandObservation command,
        string keyword
    )
    {
        var match = Regex.Match(
            command.Sql,
            @"\b" + keyword + @"\s+(?<value>@\w+|\d+)",
            RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

        if (!match.Success)
        {
            return 0;
        }

        var value = match.Groups["value"].Value;

        if (!value.StartsWith('@'))
        {
            return long.Parse(value, NumberStyles.None, CultureInfo.InvariantCulture);
        }

        var parameter = Assert.Single(
            command.Parameters,
            item =>
                string.Equals(item.Name.TrimStart('@'), value.TrimStart('@'), StringComparison.Ordinal));

        return parameter.Value switch
        {
            int number => number,
            long number => number,
            _ => throw new InvalidOperationException("Expected an integer pagination parameter."),
        };
    }

    private static async Task<ExclusionObservation> RunExclusionAsync<TGraphKey, TNodeKey, TEdgeKey>(
        NativeDatabase database,
        GraphScope<TGraphKey, TNodeKey, TEdgeKey> scope,
        TNodeKey from,
        TNodeKey to,
        TNodeKey disconnectedFrom,
        TNodeKey disconnectedTo,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        var context = scope.Binding.Context;
        GraphSupport support;
        IReadOnlyList<NativeCommandObservation> inspection;
        ConnectionState before;

        using (database.Probe.Observe())
        {
            support = scope
                .ReachabilityBetween(from, to)
                .InspectSupport();

            inspection = database.Probe.Commands;
            before = context.Database.GetDbConnection()
                .State;
        }

        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        ReadObservation positive;

        using (database.Probe.Observe())
        {
            var answer = await scope
                .ReachabilityBetween(from, to)
                .ExecuteAsync(cancellationToken);

            positive = Capture(database, answer);
        }

        ReadObservation negative;

        using (database.Probe.Observe())
        {
            var answer = await scope
                .ReachabilityBetween(disconnectedFrom, disconnectedTo)
                .ExecuteAsync(cancellationToken);

            negative = Capture(database, answer);
        }

        return new ExclusionObservation(
            support,
            inspection,
            before,
            positive,
            negative,
            ReferenceEquals(transaction, context.Database.CurrentTransaction));
    }

    private static void ConfigureSourceFilter(
        ModelBuilder model
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        model.HasGraph<NativeDirectedGraph>(graph => graph.Nodes<NativeNode>(node =>
            node.WhereSource(row => row.Id > 0)));
    }

    private static void ConfigureJoinedRoute(
        ModelBuilder model
    )
    {
        NativeGraphDefinitions.ConfigureJoined(model);
        model.HasGraph<NativeJoinedGraph>(graph => graph.AllowSelfEdges());
    }

    private static void ConfigureSelfRule(
        ModelBuilder model
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        DeclareLongGraph<SelfRuleRouteGraph, NativeNode>(
            model,
            "native.exclusion.self-rule",
            row => row.GraphId,
            row => row.Id,
            false);
    }

    private static void ConfigureHostGraphTables(
        ModelBuilder model
    )
    {
        model
            .Entity<NativeGraphInstance>()
            .ToTable("NativeGraphs")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<NativeGraphInstance>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<NativeEdge>()
            .ToTable("NativeEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<NativeEdge>()
            .Property(row => row.Payload)
            .HasMaxLength(1024);
    }

    private static void DeclareLongGraph<TGraph, TNode>(
        ModelBuilder model,
        string identity,
        Expression<Func<TNode, long>> graphKey,
        Expression<Func<TNode, long>> nodeKey,
        bool selfEdges
    )
        where TGraph : GraphAccess
        where TNode : class
    {
        model.HasGraph<TGraph>(graph =>
        {
            graph
                .HasIdentity(identity)
                .IsDirected();

            if (selfEdges)
            {
                graph.AllowSelfEdges();
            }

            graph.Instances<NativeGraphInstance>(instance => instance.HasGraphKey(row => row.Id));
            graph.Nodes<TNode>(node => node
                .HasGraphKey(graphKey)
                .HasNodeKey(nodeKey));

            graph.Edges<NativeEdge>(edge => edge
                .HasGraphKey(row => row.GraphId)
                .HasSource(row => row.FromId)
                .HasTarget(row => row.ToId));
        });
    }

    private static void ConfigureInheritance(
        ModelBuilder model
    )
    {
        ConfigureHostGraphTables(model);
        model
            .Entity<HierarchyNode>()
            .ToTable("HierarchyNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<HierarchyNode>()
            .HasDiscriminator<string>("RowKind")
            .HasValue<HierarchyNode>("base")
            .HasValue<DerivedHierarchyNode>("derived")
            .IsComplete(false);

        DeclareLongGraph<InheritanceRouteGraph, HierarchyNode>(
            model,
            "native.exclusion.inheritance",
            row => row.GraphId,
            row => row.Id,
            true);
    }

    private static void ConfigureSharedTable(
        ModelBuilder model
    )
    {
        ConfigureHostGraphTables(model);
        model
            .Entity<SplitNode>()
            .ToTable("SplitNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<SplitDetail>()
            .ToTable("SplitNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<SplitDetail>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<SplitDetail>()
            .Property(row => row.Payload)
            .HasMaxLength(64);

        model
            .Entity<SplitNode>()
            .HasOne(row => row.Detail)
            .WithOne()
            .HasForeignKey<SplitDetail>(row => row.StorageId);

        DeclareLongGraph<SharedTableRouteGraph, SplitNode>(
            model,
            "native.exclusion.shared-table",
            row => row.GraphId,
            row => row.Id,
            true);
    }

    private static async Task SeedExclusionAsync(
        NativeDatabase database,
        string profile,
        CancellationToken cancellationToken
    )
    {
        await using var seed = database.CreateContext();
        seed.Add(new NativeGraphInstance { Id = 7 });

        if (profile == "joined-endpoint")
        {
            seed.AddRange(
                new NativeJoinedNode
                {
                    StorageId = 101,
                    GraphId = 7,
                    PublicId = s_joinedFirst,
                },
                new NativeJoinedNode
                {
                    StorageId = 202,
                    GraphId = 7,
                    PublicId = s_joinedMiddle,
                },
                new NativeJoinedNode
                {
                    StorageId = 303,
                    GraphId = 7,
                    PublicId = s_joinedLast,
                });

            seed.AddRange(
                new NativeJoinedEdge
                {
                    GraphId = 7,
                    FromStorageId = 101,
                    ToStorageId = 202,
                },
                new NativeJoinedEdge
                {
                    GraphId = 7,
                    FromStorageId = 202,
                    ToStorageId = 303,
                });
        }
        else
        {
            for (var node = 1; node <= 6; node++)
            {
                if (profile == "inheritance")
                {
                    var value = node % 2 == 0
                        ? new DerivedHierarchyNode()
                        : new HierarchyNode();

                    value.GraphId = 7;
                    value.Id = node;
                    seed.Add(value);
                }
                else if (profile == "shared-table")
                {
                    seed.Add(
                        new SplitNode
                        {
                            GraphId = 7,
                            Id = node,
                            Detail = new SplitDetail { Payload = "Unmaterialized table-split host data" },
                        });
                }
                else
                {
                    seed.Add(
                        new NativeNode
                        {
                            GraphId = 7,
                            Id = node,
                            Enabled = true,
                        });
                }
            }

            var originals = GraphDirectReadTests.LiteralEdges;

            // WHY: Apply the exclusion profile while seeding originals in their declared fixture order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < originals.Count; index++)
            {
                var original = originals[index];

                if (profile == "self-rule"
                    && original.From == original.To)
                {
                    continue;
                }

                seed.Add(
                    new NativeEdge
                    {
                        GraphId = 7,
                        FromId = original.From,
                        ToId = original.To,
                        Enabled = true,
                    });
            }
        }

        await seed.SaveChangesAsync(cancellationToken);
    }

    private sealed class OpaquePredicate
    {
        private int _calls;
        internal int Calls => Volatile.Read(ref _calls);

        internal bool Allows(
            long value
        )
        {
            Interlocked.Increment(ref _calls);

            return value > 0;
        }
    }

    private sealed record LargeObservation(
        IReadOnlyList<MatrixObservation> Matrix,
        int PathHops,
        IReadOnlyList<(long From, long To)> PathSteps,
        ReadObservation PathRead
    );

    private sealed record ExclusionObservation(
        GraphSupport Support,
        IReadOnlyList<NativeCommandObservation> InspectionCommands,
        ConnectionState ConnectionBeforeExecution,
        ReadObservation Positive,
        ReadObservation Negative,
        bool HostTransactionPreserved
    );

    /// <summary>A real TPH node root whose discriminator and derived rows remain in ordinary EF roots.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public class HierarchyNode : INativeHostEntity
    {
        /// <summary>Records any host construction during observed terminals.</summary>
        public HierarchyNode()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the physical host locator.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the canonical node identity.</summary>
        public long Id { get; set; }
    }

    /// <summary>Supplies an actual second discriminator value in the shared TPH table.</summary>
    public sealed class DerivedHierarchyNode : HierarchyNode;

    /// <summary>A node whose physical table is shared with an ordinary one-to-one host detail.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SplitNode : INativeHostEntity
    {
        /// <summary>Records any host construction during observed terminals.</summary>
        public SplitNode()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the physical host locator.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the canonical node identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the host-only shared-table detail.</summary>
        public SplitDetail? Detail { get; set; }
    }

    /// <summary>An independently mapped host detail sharing its owner's native primary-key row.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SplitDetail : INativeHostEntity
    {
        /// <summary>Records any host construction during observed terminals.</summary>
        public SplitDetail()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the owner's physical locator.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets ordinary host data excluded from graph projections.</summary>
        public string Payload { get; set; } = string.Empty;
    }

    /// <summary>The actual inherited node mapping used by the exclusion control.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class InheritanceRouteGraph : GraphAccess<long, long>;

    /// <summary>The actual table-split node mapping used by the exclusion control.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SharedTableRouteGraph : GraphAccess<long, long>;

    /// <summary>A mapping that intentionally retains the default prohibition of stored self edges.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SelfRuleRouteGraph : GraphAccess<long, long>;

    private readonly record struct Pair<TNodeKey>(
        TNodeKey From,
        TNodeKey To,
        bool Forward,
        bool Reverse
    );

    private sealed record ReadObservation(
        bool Answer,
        IReadOnlyList<NativeCommandObservation> Commands,
        int HostConstructions,
        int HostMaterializations,
        int OpenReaders
    );

    private sealed record MatrixObservation(
        bool Expected,
        bool RequiresTraversal,
        ReadObservation Selected,
        ReadObservation Reference
    );
}
