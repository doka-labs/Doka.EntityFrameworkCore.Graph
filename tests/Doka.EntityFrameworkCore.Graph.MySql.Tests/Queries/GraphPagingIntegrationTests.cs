namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed class GraphPagingIntegrationTests
{
    private static readonly string[] s_expectedStringBetaBetaZ = ["beta", "Beta", "z"];
    private static readonly string[] s_expectedStringAlphaAlpha = ["alpha", "ALPHA"];
    private static readonly string[] s_expectedStringZBetaBeta = ["z", "beta", "Beta"];
    private static readonly string[] s_expectedStringAb = ["a", "b"];
    private readonly GraphDatabaseFixture _fixture;

    public GraphPagingIntegrationTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    public static TheoryData<string> SelectedTargets => GraphDirectReadTests.SelectedTargets;

    private static Type NativeFactoryType => new ServiceCollection()
        .AddEntityFrameworkDokaMySql()
        .Single(descriptor => descriptor.ServiceType == typeof(IQueryTranslationPostprocessorFactory))
        .ImplementationType!;

    private static Type NativeCompilationFactoryType => new ServiceCollection()
        .AddEntityFrameworkDokaMySql()
        .Single(descriptor => descriptor.ServiceType == typeof(IQueryCompilationContextFactory))
        .ImplementationType!;

    public static IEnumerable<TheoryDataRow<string, int>> ReplacementCases()
    {
        var selectedTargets = MariaDbTarget.Selected();

        // WHY: Preserve catalog order when generating each selected native target's test cases.
        // ReSharper disable once LoopCanBeConvertedToQuery
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
        {
            var target = selectedTargets[targetIndex];
            foreach (var replacement in new[]
                {
                    0,
                    1,
                    2,
                    3,
                    4,
                })
            {
                yield return new TheoryDataRow<string, int>(target.Alias, replacement);
            }
        }
    }

    public static IEnumerable<TheoryDataRow<string, bool>> OpaqueCompilationCases()
    {
        var selectedTargets = MariaDbTarget.Selected();

        // WHY: Preserve catalog order when generating each selected native target's test cases.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
        {
            var target = selectedTargets[targetIndex];
            yield return new TheoryDataRow<string, bool>(target.Alias, false);
            yield return new TheoryDataRow<string, bool>(target.Alias, true);
        }
    }

    /// <summary>Checks both genuine Host replacement forms while sharing equivalent singleton services.</summary>
    public static IEnumerable<TheoryDataRow<string, bool>> EquivalentReplacementCases()
    {
        var selectedTargets = MariaDbTarget.Selected();

        // WHY: Preserve catalog order when generating each selected native target's test cases.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
        {
            var target = selectedTargets[targetIndex];
            yield return new TheoryDataRow<string, bool>(target.Alias, false);
            yield return new TheoryDataRow<string, bool>(target.Alias, true);
        }
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task ToPageAsync_Offset_SeekAndPreSliceCountShareUniqueNativeOrder(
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
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var query = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .Nodes
            .Select(node => node.Key);

        using var observation = database.Probe.Observe();

        // Act
        var first = await query.ToPageAsync(new GraphPageRequest.Offset(0, 2, true), cancellationToken);
        var imported = query.ImportPosition(first.After!.Export());
        var next = await query.ToPageAsync(
            new GraphPageRequest.Seek(imported, SeekDirection.Forward, 2, true),
            cancellationToken);

        var shortened = await query.ToPageAsync(
            new GraphPageRequest.Seek(first.PositionAt(0), SeekDirection.Forward, 2),
            cancellationToken);

        var previous = await query.ToPageAsync(
            new GraphPageRequest.Seek(next.Before, SeekDirection.Backward, 2),
            cancellationToken);

        var end = await query.ToPageAsync(
            new GraphPageRequest.Seek(null, SeekDirection.Backward, 2),
            cancellationToken);

        var empty = await query.ToPageAsync(new GraphPageRequest.Offset(100, 20, true), cancellationToken);

        // Assert
        Assert.Equal(new long[] { 1, 2 }, first.Items);
        Assert.Equal(new long[] { 3, 4 }, next.Items);
        Assert.Equal(new long[] { 2, 3 }, shortened.Items);
        Assert.Equal(first.Items, previous.Items);
        Assert.Equal(new long[] { 5, 6 }, end.Items);
        Assert.Equal(6, first.TotalCount);
        Assert.Equal(6, next.TotalCount);
        Assert.Null(previous.TotalCount);
        Assert.Empty(empty.Items);
        Assert.Equal(6, empty.TotalCount);
        Assert.Null(empty.Before);
        Assert.Null(empty.After);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task ToPageAsync_ProofFreeFixedInstance_SupportsOffsetAndImportedSeekPositions(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model =>
            {
                NativeGraphDefinitions.ConfigureScalar(model);
                model.HasGraph<FixedPagingGraph>(graph =>
                {
                    graph
                        .IsDirected()
                        .AllowSelfEdges()
                        .FixedInstance(7L);

                    graph.Nodes<NativeNode>(node => node.HasNodeKey(row => row.Id));
                    graph.Edges<NativeEdge>(edge => edge
                        .HasSource(row => row.FromId)
                        .HasTarget(row => row.ToId));
                });
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await GraphDirectReadTests.SeedLiteralAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var query = context
            .Graph<FixedPagingGraph>()
            .InGraph(7)
            .Structural()
            .Nodes
            .Select(node => node.Key);

        using var observation = database.Probe.Observe();

        // Act
        var first = await query.ToPageAsync(new GraphPageRequest.Offset(0, 2, true), cancellationToken);
        var position = query.ImportPosition(first.After!.Export());
        var next = await query.ToPageAsync(
            new GraphPageRequest.Seek(position, SeekDirection.Forward, 2),
            cancellationToken);

        // Assert
        Assert.Equal(new long[] { 1, 2 }, first.Items);
        Assert.Equal(6, first.TotalCount);
        Assert.Equal(new long[] { 3, 4 }, next.Items);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task ToPageAsync_HiddenProjectionKeys_PreserveNullCollationAndDescendingSeekSemantics(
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
        var nodes = await context
            .Set<NativeNode>()
            .OrderBy(node => node.Id)
            .ToListAsync(cancellationToken);

        string?[] names = [null, "alpha", "ALPHA", "beta", "Beta", "z"];

        for (var index = 0; index < nodes.Count; index++)
        {
            nodes[index].Payload = names[index];
        }

        await context.SaveChangesAsync(cancellationToken);
        context.ChangeTracker.Clear();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var root = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .Nodes
            .Join(
                context
                    .Set<NativeNode>()
                    .Where(node => node.GraphId == 7),
                node => node.Key,
                host => host.Id,
                (node, host) => new
                {
                    node.Key,
                    Name = host.Payload,
                });

        var query = root
            .OrderBy(row => row.Name)
            .Select(row => row.Name);

        var descending = root
            .OrderByDescending(row => row.Name)
            .Select(row => row.Name);

        using var observation = database.Probe.Observe();

        // Act
        var first = await query.ToPageAsync(new GraphPageRequest.Offset(0, 3), cancellationToken);
        var next = await query.ToPageAsync(
            new GraphPageRequest.Seek(first.After, SeekDirection.Forward, 3),
            cancellationToken);

        var prior = await query.ToPageAsync(
            new GraphPageRequest.Seek(next.Before, SeekDirection.Backward, 2),
            cancellationToken);

        var reverse = await descending.ToPageAsync(new GraphPageRequest.Offset(0, 3), cancellationToken);
        var reverseNext = await descending.ToPageAsync(
            new GraphPageRequest.Seek(reverse.After, SeekDirection.Forward, 3),
            cancellationToken);

        // Assert
        Assert.Equal(new[] { null, "alpha", "ALPHA" }, first.Items);
        Assert.Equal(s_expectedStringBetaBetaZ, next.Items);
        Assert.Equal(s_expectedStringAlphaAlpha, prior.Items);
        Assert.Equal(s_expectedStringZBetaBeta, reverse.Items);
        Assert.Equal(new[] { "alpha", "ALPHA", null }, reverseNext.Items);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task ToPageAsync_ZeroSizePage_StillValidatesRequiredAnchorAndPreservesTotal(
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
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var scope = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural();

        // Act
        var page = await scope.Nodes.ToPageAsync(new GraphPageRequest.Offset(0, 0, true), cancellationToken);
        var failure = await Record.ExceptionAsync(() => scope
            .ReachableFrom(999)
            .Where(_ => false)
            .ToPageAsync(new GraphPageRequest.Offset(0, 0), cancellationToken));

        // Assert
        Assert.Empty(page.Items);
        Assert.Equal(6, page.TotalCount);
        Assert.IsType<GraphReferenceException>(failure);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task ImportPosition_Position_RoundtripSurvivesAnchorDeletionAndIndependentModelBinding(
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
        byte[] exported;
        IModel originalModel;

        await using (var context = database.CreateContext())
        await using (var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken))
        {
            originalModel = context.Model;
            var first = await context
                .Graph<NativeDirectedGraph>()
                .InGraph(7)
                .Structural()
                .Nodes
                .OrderByDescending(node => node.Key)
                .Select(node => node.Key)
                .ToPageAsync(new GraphPageRequest.Offset(0, 1), cancellationToken);

            exported = first.After!.Export();
            await transaction.CommitAsync(cancellationToken);
        }

        var options = new DbContextOptionsBuilder<NativeContext>();
        database.ConfigureAutomaticOptions(options, false, true);
        options.EnableServiceProviderCaching(false);
        await using var reader = new NativeContext(options.Options) { EngineVersion = database.Target.ServerVersion };
        database.TrackContext(reader);
        await reader
            .Set<NativeNode>()
            .Where(node => node.GraphId == 7 && node.Id == 6)
            .ExecuteDeleteAsync(cancellationToken);

        await using var current =
            await reader.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var query = reader
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .Nodes
            .OrderByDescending(node => node.Key)
            .Select(node => node.Key);

        // Act
        var imported = query.ImportPosition(exported);
        var page = await query.ToPageAsync(
            new GraphPageRequest.Seek(imported, SeekDirection.Forward, 2, true),
            cancellationToken);

        // Assert
        Assert.Equal(new long[] { 5, 4 }, page.Items);
        Assert.Equal(5, page.TotalCount);
        Assert.NotSame(originalModel, reader.Model);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(ReplacementCases))]
    public async Task ToPageAsync_LongOffset_ComposesActualNativeAndFinalHostPostprocessors(
        string target,
        int replacement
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
        await using var context = new NativeContext(ReplacementOptions(database, replacement))
        {
            EngineVersion = database.Target.ServerVersion,
        };

        database.TrackContext(context);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var query = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .Nodes
            .Join(
                context
                    .Set<NativeNode>()
                    .Where(row => row.GraphId == 7)
                    .TagWith("host-page-tag"),
                node => node.Key,
                row => row.Id,
                (node, row) => row.Payload);

        using var observation = database.Probe.Observe();

        // Act
        var page = await query.ToPageAsync(new GraphPageRequest.Offset(long.MaxValue, 2, true), cancellationToken);

        // Assert
        Assert.Empty(page.Items);
        Assert.Equal(6, page.TotalCount);
        Assert.Contains(
            database.Probe.Commands,
            command => command.Sql.Contains("OFFSET", StringComparison.Ordinal)
                && command.Parameters.Any(parameter => parameter.Value is long.MaxValue));

        Assert.Contains(
            database.Probe.Commands,
            command => command.Sql.Contains(
                "host-page-tag",
                StringComparison.Ordinal));

        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql.Contains(
                    "__doka_graph_long_offset_1",
                    StringComparison.Ordinal)
                || command.Sql.Contains("doka-graph-long-offset-1", StringComparison.Ordinal));

        if (replacement != 0)
        {
            Assert.Contains(
                database.Probe.Commands,
                command => command.Sql.Contains(
                    "host-factory-witness",
                    StringComparison.Ordinal));
        }

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>
    /// Retains real before/after Graph registration timing without duplicating equivalent DI containers.
    /// </summary>
    /// <param name="target">The actual retained native server profile.</param>
    /// <param name="specific">Whether the Host replaces one specific native implementation.</param>
    [Theory]
    [MemberData(nameof(EquivalentReplacementCases))]
    public async Task GetService_EquivalentHostReplacementTimings_ShareSingletonsAndKeepDistinctScopes(
        string target,
        bool specific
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

        await using var before = new NativeContext(
            ReplacementOptions(
                database,
                specific
                    ? 3
                    : 1))
        {
            EngineVersion = database.Target.ServerVersion,
        };

        await using var after = new NativeContext(
            ReplacementOptions(
                database,
                specific
                    ? 4
                    : 2))
        {
            EngineVersion = database.Target.ServerVersion,
        };

        database.TrackContext(before);
        database.TrackContext(after);
        using var observation = database.Probe.Observe();

        // Act
        var firstSingleton = before.GetService<IModelSource>();
        var secondSingleton = after.GetService<IModelSource>();
        var firstFactory = before
            .GetService<IQueryTranslationPostprocessorFactory>();

        var secondFactory = after
            .GetService<IQueryTranslationPostprocessorFactory>();

        var firstSql = before
            .Set<NativeNode>()
            .Take(1)
            .ToQueryString();

        var secondSql = after
            .Set<NativeNode>()
            .Take(1)
            .ToQueryString();

        // Assert
        Assert.Same(firstSingleton, secondSingleton);
        Assert.Same(before.Model, after.Model);
        Assert.NotSame(firstFactory, secondFactory);
        Assert.Contains("host-factory-witness", firstSql, StringComparison.Ordinal);
        Assert.Contains("host-factory-witness", secondSql, StringComparison.Ordinal);
        Assert.Empty(database.Probe.Commands);
        Assert.Equal(
            ConnectionState.Closed,
            before.Database.GetDbConnection()
                .State);

        Assert.Equal(
            ConnectionState.Closed,
            after.Database.GetDbConnection()
                .State);
    }

    [Theory]
    [MemberData(nameof(OpaqueCompilationCases))]
    public async Task ToListAsync_OpaqueCompilationFactory_PreservesHostQueriesAndRejectsGraphBeforeIo(
        string target,
        bool specific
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
        var options = new DbContextOptionsBuilder<NativeContext>();
        database.ConfigureAutomaticOptions(options, false, true);
        options.EnableServiceProviderCaching(false);

        if (specific)
        {
            var replace = typeof(DbContextOptionsBuilder)
                .GetMethods()
                .Single(method =>
                    method.Name == nameof(DbContextOptionsBuilder.ReplaceService)
                    && method.GetGenericArguments()
                        .Length
                    == 3);

            replace
                .MakeGenericMethod(
                    typeof(IQueryCompilationContextFactory),
                    NativeCompilationFactoryType,
                    typeof(OpaqueCompilationFactory))
                .Invoke(options, []);
        }
        else
        {
            options.ReplaceService<IQueryCompilationContextFactory,
                OpaqueCompilationFactory>();
        }

        await using var context = new NativeContext(options.Options) { EngineVersion = database.Target.ServerVersion };
        database.TrackContext(context);
        var query = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .Nodes
            .Select(node => node.Key);

        // Act
        var host = await context
            .Set<NativeNode>()
            .Where(row => row.GraphId == 7)
            .OrderBy(row => row.Id)
            .Select(row => row.Id)
            .ToListAsync(cancellationToken);

        var hostCommands = database.Probe.Commands;
        using var observation = database.Probe.Observe();
        var failure =
            await Record.ExceptionAsync(() => query.ToPageAsync(new GraphPageRequest.Offset(0, 2), cancellationToken));

        // Assert
        Assert.Equal(
            new long[]
            {
                1,
                2,
                3,
                4,
                5,
                6,
            },
            host);

        Assert.Contains(
            hostCommands,
            command => command.Sql.Contains(
                "host-opaque-compilation-witness",
                StringComparison.Ordinal));

        Assert.Equal(
            GraphQueryFailureReason.UnsupportedCombination,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.Empty(database.Probe.Commands);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(
            ConnectionState.Closed,
            context.Database.GetDbConnection()
                .State);
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task ToPageAsync_GuidAndBinary_SeekFollowActualNativeOrderWithoutClrComparison(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureBinaryOrder,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        context.Add(new NativeGraphInstance { Id = 7 });
        Guid[] identities =
        [
            Guid.Parse("00000100-0000-0000-0000-000000000001"),
            Guid.Parse("00000001-0000-0000-0000-000000000001"),
            Guid.Parse("00010000-0000-0000-0000-000000000001"),
            Guid.Parse("01000000-0000-0000-0000-000000000001"),
        ];

        byte[][] binary = [[128, 0], [0], [255], [1, 0]];

        for (var index = 0; index < identities.Length; index++)
        {
            var entry = context.Add(
                new NativeJoinedNode
                {
                    GraphId = 7,
                    PublicId = identities[index],
                });

            entry.Property<byte[]>("SortBytes")
                .CurrentValue = binary[index];
        }

        await context.SaveChangesAsync(cancellationToken);
        context.ChangeTracker.Clear();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var nativeGuidOrder = await context
            .Set<NativeJoinedNode>()
            .OrderBy(row => row.PublicId)
            .Select(row => row.PublicId)
            .ToListAsync(cancellationToken);

        var nativeBinaryOrder = await context
            .Set<NativeJoinedNode>()
            .OrderBy(row => EF.Property<byte[]>(row, "SortBytes"))
            .Select(row => row.PublicId)
            .ToListAsync(cancellationToken);

        var scope = context
            .Graph<NativeJoinedGraph>()
            .InGraph(7)
            .Structural();

        var guids = scope.Nodes.Select(node => node.Key);
        var bytes = scope
            .Nodes
            .Join(
                context.Set<NativeJoinedNode>(),
                node => node.Key,
                row => row.PublicId,
                (node, row) => row)
            .OrderBy(row => EF.Property<byte[]>(row, "SortBytes"))
            .Select(row => row.PublicId);

        using var observation = database.Probe.Observe();

        // Act
        var guidFirst = await guids.ToPageAsync(new GraphPageRequest.Offset(0, 2), cancellationToken);
        var guidNext = await guids.ToPageAsync(
            new GraphPageRequest.Seek(guidFirst.After, SeekDirection.Forward, 2),
            cancellationToken);

        var binaryFirst = await bytes.ToPageAsync(new GraphPageRequest.Offset(0, 2), cancellationToken);
        var imported = bytes.ImportPosition(binaryFirst.After!.Export());
        var binaryNext = await bytes.ToPageAsync(
            new GraphPageRequest.Seek(imported, SeekDirection.Forward, 2),
            cancellationToken);

        var binaryPrevious = await bytes.ToPageAsync(
            new GraphPageRequest.Seek(binaryNext.Before, SeekDirection.Backward, 2),
            cancellationToken);

        // Assert
        Assert.Equal(nativeGuidOrder.Take(2), guidFirst.Items);
        Assert.Equal(nativeGuidOrder.Skip(2), guidNext.Items);
        Assert.Equal(nativeBinaryOrder.Take(2), binaryFirst.Items);
        Assert.Equal(nativeBinaryOrder.Skip(2), binaryNext.Items);
        Assert.Equal(binaryFirst.Items, binaryPrevious.Items);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task ExplorePageAsync_Exploration_SeparatesUnprovedPageAndCountFromBudgetStopAndCancellation(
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
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var query = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .WithQueryOptions(new GraphQueryOptions { MaxElapsedTime = TimeSpan.Zero })
            .Nodes;

        var request = new GraphPageRequest.Offset(0, 2, true);
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        await canceled.CancelAsync();

        // Act
        var result = await query.ExplorePageAsync(request, cancellationToken);
        var exactFailure = await Record.ExceptionAsync(() => query.ToPageAsync(request, cancellationToken));
        var cancellation = await Record.ExceptionAsync(() => query.ExplorePageAsync(request, canceled.Token));

        // Assert
        Assert.False(result.IsComplete);
        Assert.True(result.TotalCountRequested);
        Assert.Null(result.ProvenPage);
        Assert.Null(result.ProvenTotalCount);
        Assert.Empty(result.Candidates);
        Assert.Equal(GraphStopReason.ElapsedTimeLimit, result.StopReason);
        Assert.IsType<GraphBudgetExceededException>(exactFailure);
        Assert.IsType<OperationCanceledException>(cancellation, exactMatch: false);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task ToPageAsync_ConvertedScalarIdentity_RoundtripsThroughItsDeclaredPrimitiveCodec(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            NativeGraphDefinitions.ConfigureConverted,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        context.Add(new NativeGraphInstance { Id = 7 });
        context.AddRange(
            new NativeConvertedNode
            {
                GraphId = 7,
                Id = new NativeCode("alpha"),
            },
            new NativeConvertedNode
            {
                GraphId = 7,
                Id = new NativeCode("Beta"),
            },
            new NativeConvertedNode
            {
                GraphId = 7,
                Id = new NativeCode("gamma"),
            });

        await context.SaveChangesAsync(cancellationToken);
        context.ChangeTracker.Clear();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var query = context
            .Graph<NativeConvertedGraph>()
            .InGraph(7)
            .Structural()
            .Nodes
            .OrderByDescending(node => node.Key)
            .Select(node => node.Key);

        // Act
        var first = await query.ToPageAsync(new GraphPageRequest.Offset(0, 1), cancellationToken);
        var imported = query.ImportPosition(first.After!.Export());
        var next = await query.ToPageAsync(
            new GraphPageRequest.Seek(imported, SeekDirection.Forward, 2, true),
            cancellationToken);

        // Assert
        Assert.Equal(new[] { new NativeCode("gamma") }, first.Items);
        Assert.Equal(new[] { new NativeCode("Beta"), new NativeCode("alpha") }, next.Items);
        Assert.Equal(3, next.TotalCount);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task ToPageAsync_CompositeIdentity_KeepsAllHiddenComponentsAfterDuplicateProjection(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            NativeGraphDefinitions.ConfigureComposite,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        context.Add(
            new NativeCompositeInstance
            {
                Tenant = 3,
                Graph = 7,
            });

        foreach (var kind in new[] { 1, 2 })
        {
            context.Add(
                new NativeCompositeNode
                {
                    Tenant = 3,
                    Graph = 7,
                    Kind = kind,
                    Local = "a",
                });

            context.Add(
                new NativeCompositeNode
                {
                    Tenant = 3,
                    Graph = 7,
                    Kind = kind,
                    Local = "b",
                });
        }

        await context.SaveChangesAsync(cancellationToken);
        context.ChangeTracker.Clear();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var query = context
            .Graph<NativeCompositeGraph>()
            .InGraph(new NativeScopeKey(3, 7))
            .Structural()
            .Nodes
            .Select(node => node.Key.Local);

        // Act
        var first = await query.ToPageAsync(new GraphPageRequest.Offset(0, 2, true), cancellationToken);
        var imported = query.ImportPosition(first.After!.Export());
        var next = await query.ToPageAsync(
            new GraphPageRequest.Seek(imported, SeekDirection.Forward, 2, true),
            cancellationToken);

        // Assert
        Assert.Equal(s_expectedStringAb, first.Items);
        Assert.Equal(s_expectedStringAb, next.Items);
        Assert.Equal(4, first.TotalCount);
        Assert.Equal(4, next.TotalCount);
        Assert.NotEqual(first.After.Export(), next.After!.Export());
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task Select_Import_RejectsMissingExtraAndWrongTypedComponentsBeforeNativeIo(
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
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var query = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .Nodes
            .Select(node => node.Key);

        var page = await query.ToPageAsync(new GraphPageRequest.Offset(0, 1), cancellationToken);
        var original = page.After!.Export();
        var missing = JsonNode.Parse(original)!.AsArray();
        missing[3]!
            .AsArray()
            .RemoveAt(0);

        var extra = JsonNode.Parse(original)!.AsArray();
        extra[3]!
            .AsArray()
            .Add(new JsonArray("i64", "9"));

        var wrongType = JsonNode.Parse(original)!.AsArray();
        wrongType[3]!
            .AsArray()[0] = new JsonArray("string", "wrong");

        byte[][] malformed =
        [
            Encoding.UTF8.GetBytes(missing.ToJsonString()),
            Encoding.UTF8.GetBytes(extra.ToJsonString()), Encoding.UTF8.GetBytes(wrongType.ToJsonString()),
        ];

        using var observation = database.Probe.Observe();

        // Act
        var failures = malformed
            .Select(bytes => Record.Exception(() => query.ImportPosition(bytes)))
            .ToArray();

        var foreignPosition = await Record.ExceptionAsync(() => query
            .Where(key => key > 1)
            .ToPageAsync(
                new GraphPageRequest.Seek(page.After, SeekDirection.Forward, 2),
                cancellationToken));

        // Assert
        Assert.All(
            failures,
            failure => Assert.Equal(
                GraphQueryFailureReason.InvalidPosition,
                Assert.IsType<GraphQueryException>(failure)
                    .Reason));

        Assert.Equal(
            GraphQueryFailureReason.InvalidPosition,
            Assert.IsType<GraphQueryException>(foreignPosition)
                .Reason);

        Assert.Empty(database.Probe.Commands);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task ImportPosition_LogicalDirectnessOrderPositions_IgnorePrivateWorkspaceIdentityAcrossContexts(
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
        byte[] exported;
        IReadOnlyList<long> firstItems;

        await using (var context = database.CreateContext())
        await using (var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken))
        {
            var first = await context
                .Graph<NativeDirectedGraph>()
                .InGraph(7)
                .Structural()
                .ReachableFrom(1)
                .SelectConnections()
                .OrderBy(connection => connection.IsDirect)
                .Select(connection => connection.Node.Key)
                .ToPageAsync(new GraphPageRequest.Offset(0, 2), cancellationToken);

            firstItems = first.Items;
            exported = first.After!.Export();
            await transaction.CommitAsync(cancellationToken);
        }

        var options = new DbContextOptionsBuilder<NativeContext>();
        database.ConfigureAutomaticOptions(options, false, true);
        options.EnableServiceProviderCaching(false);
        await using var reader = new NativeContext(options.Options) { EngineVersion = database.Target.ServerVersion };
        database.TrackContext(reader);
        await using var current = await reader.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var query = reader
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .ReachableFrom(1)
            .SelectConnections()
            .OrderBy(connection => connection.IsDirect)
            .Select(connection => connection.Node.Key);

        // Act
        var imported = query.ImportPosition(exported);
        var page = await query.ToPageAsync(
            new GraphPageRequest.Seek(imported, SeekDirection.Forward, 2, true),
            cancellationToken);

        // Assert
        Assert.Equal(new long[] { 4, 5 }, firstItems);
        Assert.Equal(new long[] { 2, 3 }, page.Items);
        Assert.Equal(4, page.TotalCount);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    private static void ConfigureBinaryOrder(
        ModelBuilder model
    )
    {
        NativeGraphDefinitions.ConfigureJoined(model);
        model
            .Entity<NativeJoinedNode>()
            .Property<byte[]>("SortBytes")
            .HasColumnType("varbinary(16)");
    }

    private static DbContextOptions<NativeContext> ReplacementOptions(
        NativeDatabase database,
        int replacement
    )
    {
        var options = new DbContextOptionsBuilder<NativeContext>();

        // WHY: Keep fixture scaffolding first in EF's order-sensitive replacement dictionary.
        // The Host factory still changes before or after UseGraphs as the case requires.
        options.ReplaceService<IModelCacheKeyFactory, NativeModelCacheKeyFactory>();

        if (replacement is 1 or 3)
        {
            ReplaceFactory(options, replacement == 3);
        }

        database.ConfigureAutomaticOptions(options, false, true);

        if (replacement is 2 or 4)
        {
            ReplaceFactory(options, replacement == 4);
        }

        return options.Options;
    }

    private static void ReplaceFactory(
        DbContextOptionsBuilder options,
        bool specific
    )
    {
        var method = typeof(DbContextOptionsBuilder)
            .GetMethods()
            .Single(candidate => candidate.Name == nameof(DbContextOptionsBuilder.ReplaceService)
                && candidate.GetGenericArguments()
                    .Length
                == (specific
                    ? 3
                    : 2));

        Type[] arguments = specific
            ?
            [
                typeof(IQueryTranslationPostprocessorFactory),
                NativeFactoryType, typeof(WitnessFactory),
            ]
            :
            [
                typeof(IQueryTranslationPostprocessorFactory),
                typeof(WitnessFactory),
            ];

        method
            .MakeGenericMethod(arguments)
            .Invoke(options, []);
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class FixedPagingGraph : GraphAccess<long, long>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class OpaqueCompilationFactory
        : IQueryCompilationContextFactory
    {
        private readonly IQueryCompilationContextFactory _inner;

        public OpaqueCompilationFactory(
            IServiceProvider services
        )
        {
            _inner = (IQueryCompilationContextFactory)
                ActivatorUtilities.CreateInstance(services, NativeCompilationFactoryType);
        }

        public QueryCompilationContext Create(
            bool async
        )
        {
            var context = _inner.Create(async);
            context.Tags.Add("host-opaque-compilation-witness");

            return context;
        }
    }

    private sealed class WitnessFactory : IQueryTranslationPostprocessorFactory
    {
        private readonly IServiceProvider _services;

        public WitnessFactory(
            IServiceProvider services
        )
        {
            _services = services;
        }

        public QueryTranslationPostprocessor Create(
            QueryCompilationContext context
        )
        {
            context.Tags.Add("host-factory-witness");
            var native = (IQueryTranslationPostprocessorFactory)
                ActivatorUtilities.CreateInstance(_services, NativeFactoryType);

            return native.Create(context);
        }
    }
}
