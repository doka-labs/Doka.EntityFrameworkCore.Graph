namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed class GraphSetQueryIntegrationTests
{
    private static readonly bool[] s_expectedBoolTrueTrueFalseFalse = [true, true, false, false];
    private static readonly bool[] s_expectedBoolTrueTrueFalseTrue = [true, true, false, true];
    private static readonly string[] s_expectedString0001008000Ff = ["00", "0100", "8000", "FF"];
    private readonly GraphDatabaseFixture _fixture;

    public GraphSetQueryIntegrationTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    public static TheoryData<string> SelectedTargets => GraphDirectReadTests.SelectedTargets;

    public static TheoryData<string, bool> CacheTargets
    {
        get
        {
            var targets = new TheoryData<string, bool>();
            var selected = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < selected.Count; index++)
            {
                var target = selected[index];
                targets.Add(target.Alias, false);
                targets.Add(target.Alias, true);
            }

            return targets;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Get_ResultProtocolEnumProducerAndValidator_ShareTheNativeNumericMapping(
        bool installed
    )
    {
        // Arrange
        var options = new DbContextOptionsBuilder<NativeContext>()
            .UseMySql(
                "Server=localhost;Database=graph_result_metadata;User ID=unused",

                // WHY: This numeric metadata control shares the retained profile, not an obsolete patch input.
                MySqlServerVersion.MariaDb(new Version(12, 3, 3)),
                provider => provider.UseGraphs())
            .ReplaceService<IModelCacheKeyFactory, NativeModelCacheKeyFactory>()
            .Options;

        using var context = new NativeContext(options)
        {
            Configuration = model =>
            {
                NativeGraphDefinitions.ConfigureScalar(model);

                if (installed)
                {
                    model.HasGraph<NativeDirectedGraph>(graph => graph.UseInstalledWorksets("ResultProtocol"));
                }
            },
        };

        // Act
        var definition = GraphModelMapping.Get(context.Model, typeof(NativeDirectedGraph));
        var result = definition.Workset.RequireResult(definition);
        var direct = result.FindProperty("Direct")!;
        var kind = result.FindProperty("Kind")!.GetRelationalTypeMapping();
        var effect = result.FindProperty("EffectKind")!.GetRelationalTypeMapping();

        // Assert
        Assert.Equal(typeof(int), kind.Converter!.ProviderClrType);
        Assert.Equal(typeof(int), effect.Converter!.ProviderClrType);
        Assert.Equal(typeof(int), direct.ClrType);
        Assert.False(direct.IsNullable);

        if (installed)
        {
            Assert.All(
                definition.Workset.InstalledResultEntities,
                role =>
                {
                    Assert.Equal(typeof(int), role.FindProperty("Direct")!.ClrType);
                    Assert.False(role.FindProperty("Direct")!.IsNullable);
                });
        }

        Assert.Equal(
            ConnectionState.Closed,
            context.Database.GetDbConnection()
                .State);
    }

    [Theory]
    [MemberData(nameof(CacheTargets))]
    public async Task ToListAsync_RepeatedComposedQueries_ReuseCompilationWithoutAliasingSimultaneousProducers(
        string target,
        bool installed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var configure = CacheModel(installed);
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await GraphDirectReadTests.SeedLiteralAsync(database, cancellationToken);
        await using var context = CacheContext(database, configure);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var query = CacheQuery(context);
        using var observation = database.Probe.Observe();

        // Act
        var first = await query.ToListAsync(cancellationToken);
        var compiledFirst = database.Probe.QueryCompilations;
        var firstCommands = database.Probe.Commands;
        using var repeatedObservation = database.Probe.Observe();
        var repeated = await query.ToListAsync(cancellationToken);
        var secondCommands = database.Probe.Commands;

        // Assert
        Assert.Equal(new long[] { 2, 3, 4, 5 }, first);
        Assert.Equal(first, repeated);
        Assert.True(compiledFirst > 0);
        Assert.Equal(0, database.Probe.QueryCompilations);
        Assert.Equal(
            firstCommands
                .Where(command => command.Sql.Contains(
                    GraphQueryRelation.NativeOutputTag,
                    StringComparison.Ordinal))
                .Select(command => command.Sql),
            secondCommands
                .Where(command =>
                    command.Sql.Contains(GraphQueryRelation.NativeOutputTag, StringComparison.Ordinal))
                .Select(command => command.Sql));

        if (!installed)
        {
            var firstTables = firstCommands
                .Where(command => command.Sql.StartsWith(
                    "CREATE TEMPORARY TABLE",
                    StringComparison.Ordinal))
                .Select(command => command.Sql)
                .ToArray();

            Assert.Equal(6, firstTables.Length);
            Assert.Equal(
                6,
                firstTables
                    .Distinct(StringComparer.Ordinal)
                    .Count());

            Assert.Equal(
                firstTables,
                secondCommands
                    .Where(command => command.Sql.StartsWith(
                        "CREATE TEMPORARY TABLE",
                        StringComparison.Ordinal))
                    .Select(command => command.Sql));
        }

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    /// <summary>Recompiles an explicitly evicted query without losing native result or workspace ownership.</summary>
    /// <param name="target">The actual retained native server profile.</param>
    /// <param name="installed">Whether the result uses explicitly installed workspace tables.</param>
    [Theory]
    [MemberData(nameof(CacheTargets))]
    public async Task Observe_EvictedCompilation_PreservesResultsAndReleasesActualWorkspaceOwnership(
        string target,
        bool installed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var configure = CacheModel(installed);
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await GraphDirectReadTests.SeedLiteralAsync(database, cancellationToken);
        await using var context = CacheContext(database, configure);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var query = CacheQuery(context);
        var first = await query.ToListAsync(cancellationToken);
        var cache = (MemoryCache)context
            .GetService<IMemoryCache>();

        // Act
        using var observation = database.Probe.Observe();
        cache.Compact(1.0);
        var repeated = await query.ToListAsync(cancellationToken);
        var compilations = database.Probe.QueryCompilations;
        var remainingRows = 0L;

        if (installed)
        {
            var definition = GraphModelMapping.Get(context.Model, typeof(NativeDirectedGraph));
            var roles = definition.Workset.InstalledResultStorageEntities.ToArray();

            // WHY: Complete each installed result count before adding it to the shared remaining-row total.
            // ReSharper disable once LoopCanBeConvertedToQuery
            foreach (var roleValue in roles)
            {
                remainingRows += await context
                    .Set<Dictionary<string, object>>(roleValue.Name)
                    .LongCountAsync(cancellationToken);
            }
        }

        // Assert
        Assert.Equal(new long[] { 2, 3, 4, 5 }, first);
        Assert.Equal(first, repeated);
        Assert.True(compilations > 0);
        Assert.Equal(0, remainingRows);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    /// <summary>Shares compiler services while attributing callbacks only to the observed database.</summary>
    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task Observe_SharedCompilationObserver_IgnoresAForeignRegisteredContext(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var first = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var second = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = first.CreateContext();
        await using var foreign = second.CreateContext();
        var prefix = "compilation-owner-"
            + Guid
                .NewGuid()
                .ToString("N");

        var firstServices = context.GetService<IModelSource>();
        var secondServices = foreign.GetService<IModelSource>();

        // Act
        using var firstObservation = first.Probe.Observe();
        var foreignSql = foreign
            .Set<NativeNode>()
            .TagWith(prefix + "-foreign")
            .ToQueryString();

        var afterForeign = first.Probe.QueryCompilations;
        var firstSql = context
            .Set<NativeNode>()
            .TagWith(prefix + "-first")
            .ToQueryString();

        var afterFirst = first.Probe.QueryCompilations;
        using var secondObservation = second.Probe.Observe();
        var secondSql = foreign
            .Set<NativeNode>()
            .TagWith(prefix + "-second")
            .ToQueryString();

        var afterSecond = second.Probe.QueryCompilations;

        // Assert
        Assert.Same(firstServices, secondServices);
        Assert.Equal(0, afterForeign);
        Assert.Equal(1, afterFirst);
        Assert.Equal(1, afterSecond);
        Assert.Equal(1, first.Probe.QueryCompilations);
        Assert.Contains(prefix + "-foreign", foreignSql, StringComparison.Ordinal);
        Assert.Contains(prefix + "-first", firstSql, StringComparison.Ordinal);
        Assert.Contains(prefix + "-second", secondSql, StringComparison.Ordinal);
        Assert.Empty(first.Probe.Commands);
        Assert.Empty(second.Probe.Commands);
        Assert.Equal(
            ConnectionState.Closed,
            context.Database.GetDbConnection()
                .State);

        Assert.Equal(
            ConnectionState.Closed,
            foreign.Database.GetDbConnection()
                .State);
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task ToListAsync_MultiOrigin_SeekKeepsRepeatedPhysicalEdgesAcrossBoundedFrontierPages(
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

        await using (var seed = database.CreateContext())
        {
            seed.Add(new NativeGraphInstance { Id = 7 });

            for (long id = 1; id <= 143; id++)
            {
                seed.Add(
                    new NativeNode
                    {
                        GraphId = 7,
                        Id = id,
                        Enabled = true,
                    });
            }

            for (long id = 1; id <= 140; id++)
            {
                seed.Add(
                    new NativeEdge
                    {
                        GraphId = 7,
                        FromId = id,
                        ToId = 141,
                        Enabled = true,
                    });
            }

            seed.Add(
                new NativeEdge
                {
                    GraphId = 7,
                    FromId = 141,
                    ToId = 142,
                    Enabled = true,
                });

            seed.Add(
                new NativeEdge
                {
                    GraphId = 7,
                    FromId = 142,
                    ToId = 143,
                    Enabled = true,
                });

            await seed.SaveChangesAsync(cancellationToken);
        }

        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var scope = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural();

        using var observation = database.Probe.Observe();

        // Act
        var pairs = await scope
            .ConnectionsFrom(node => node.Key <= 140)
            .OrderBy(pair => pair.Source.Key)
            .ThenBy(pair => pair.Target.Key)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(420, pairs.Count);
        Assert.Equal(140, pairs.Count(pair => pair.IsDirect));
        Assert.Equal(
            140,
            pairs
                .Select(pair => pair.Source.Key)
                .Distinct()
                .Count());

        Assert.All(
            pairs.GroupBy(pair => pair.Source.Key),
            origin =>
                Assert.Equal(new long[] { 141, 142, 143 }, origin.Select(pair => pair.Target.Key)));

        Assert.DoesNotContain(
            database.Probe.Commands,
            command =>
                command.Sql.Contains("OFFSET", StringComparison.OrdinalIgnoreCase));

        Assert.All(database.Probe.Commands, command => Assert.Equal(0, command.OpenReadersAtStart));
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task ToListAsync_NativePopulation_ComposesFilterProjectionAndExactCount(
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

        using var observation = database.Probe.Observe();

        // Act
        var values = await scope
            .Nodes
            .Where(node => node.Key >= 4)
            .Select(node => node.Key)
            .OrderByDescending(key => key)
            .ToListAsync(cancellationToken);

        var count = await scope
            .Nodes
            .Where(node => node.Key >= 4)
            .LongCountAsync(cancellationToken);

        var edges = await scope
            .Edges
            .Where(edge => edge.Source == 1)
            .Select(edge => edge.Target)
            .OrderBy(key => key)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(new long[] { 6, 5, 4 }, values);
        Assert.Equal(3, count);
        Assert.Equal(new long[] { 2, 3 }, edges);
        Assert.Contains(database.Probe.Commands, command => command.Sql.Contains("COUNT(*)", StringComparison.Ordinal));
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task ToListAsync_MultiAnchorFrontier_PreservesOriginPairsAndNativeDirectFlags(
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
        var reached = await scope
            .ReachableFrom(new long[] { 1, 3, 1 })
            .Select(node => node.Key)
            .OrderBy(key => key)
            .ToListAsync(cancellationToken);

        var pairs = await scope
            .ConnectionsFrom(node => node.Key == 1 || node.Key == 3)
            .OrderBy(pair => pair.Source.Key)
            .ThenBy(pair => pair.Target.Key)
            .ToListAsync(cancellationToken);

        var direct = await scope
            .ReachableFrom(1)
            .SelectConnections()
            .OrderBy(connection => connection.Node.Key)
            .ToListAsync(cancellationToken);

        var combined = await scope
            .ReachableFrom(new long[] { 1, 3, 1 })
            .SelectConnections()
            .OrderBy(connection => connection.Node.Key)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(new long[] { 2, 3, 4, 5 }, reached);
        Assert.Equal(
            new[]
            {
                (1L, 2L),
                (1L, 3L),
                (1L, 4L),
                (1L, 5L),
                (3L, 4L),
                (3L, 5L),
            },
            pairs.Select(pair => (pair.Source.Key, pair.Target.Key)));

        Assert.Equal(s_expectedBoolTrueTrueFalseFalse, direct.Select(connection => connection.IsDirect));
        Assert.Equal(new long[] { 2, 3, 4, 5 }, combined.Select(connection => connection.Node.Key));
        Assert.Equal(s_expectedBoolTrueTrueFalseTrue, combined.Select(connection => connection.IsDirect));
        Assert.Equal(
            combined.Select(connection => (connection.Node.Key, connection.IsDirect)),
            pairs
                .GroupBy(pair => pair.Target.Key)
                .OrderBy(group => group.Key)
                .Select(group => (group.Key, group.Any(pair => pair.IsDirect))));

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task ToListAsync_Direct_ReverseAndGraphCompositionShareTheActualReadOwner(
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

        using var observation = database.Probe.Observe();

        // Act
        var incoming = await scope
            .IncomingNeighborsOf(4)
            .Select(node => node.Key)
            .OrderBy(key => key)
            .ToListAsync(cancellationToken);

        var outgoing = await scope
            .OutgoingEdgesOf(1)
            .Select(edge => edge.Target)
            .OrderBy(key => key)
            .ToListAsync(cancellationToken);

        var reverse = await scope
            .ReachableTo(4)
            .Select(node => node.Key)
            .OrderBy(key => key)
            .ToListAsync(cancellationToken);

        var composed = await scope
            .Nodes
            .WhereExists(scope.ReachableFrom(1), (left, right) => left.Key == right.Key)
            .Select(node => node.Key)
            .OrderBy(key => key)
            .ToListAsync(cancellationToken);

        var oriented = await scope
            .IncomingOrientedEdgesOf(4)
            .Where(step => step.IsReversed && step.From.Key == 4)
            .OrderBy(step => step.To.Key)
            .Select(step => new
            {
                Node = step.To.Key,
                step.Edge.Source,
                step.Edge.Target,
            })
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(new long[] { 2, 4, 5 }, incoming);
        Assert.Equal(new long[] { 2, 3 }, outgoing);
        Assert.Equal(new long[] { 1, 2, 3, 5 }, reverse);
        Assert.Equal(new long[] { 2, 3, 4, 5 }, composed);
        Assert.Equal(new long[] { 2, 4, 5 }, oriented.Select(step => step.Node));
        Assert.All(
            oriented,
            step =>
            {
                Assert.Equal(step.Node, step.Source);
                Assert.Equal(4, step.Target);
            });

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.All(database.Probe.Commands, command => Assert.Equal(0, command.OpenReadersAtStart));
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task ToListAsync_EmptyOutput_StillValidatesRequiredAnchorsAndReleasesNativeTables(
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

        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(() => scope
            .ReachableFrom(999)
            .Where(_ => false)
            .ToListAsync(cancellationToken));

        var stillUsable = await scope.Nodes.AnyAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphReferenceRole.Node,
            Assert.IsType<GraphReferenceException>(failure)
                .Role);

        Assert.True(stillUsable);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Equal(
            database.Probe.Commands.Count(command => command.Sql.StartsWith(
                "CREATE TEMPORARY TABLE",
                StringComparison.Ordinal)),
            database.Probe.Commands.Count(command =>
                command.Sql.StartsWith("DROP TEMPORARY TABLE", StringComparison.Ordinal)));
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task ToListAsync_ConvertedNativeKeys_KeepCollationDeduplicationAndStoredRepresentatives(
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

        await using (var seed = database.CreateContext())
        {
            seed.Add(new NativeGraphInstance { Id = 7 });
            seed.AddRange(
                new NativeConvertedNode
                {
                    GraphId = 7,
                    Id = new NativeCode("Caf\u00e9"),
                },
                new NativeConvertedNode
                {
                    GraphId = 7,
                    Id = new NativeCode("Fin"),
                });

            seed.Add(
                new NativeConvertedEdge
                {
                    GraphId = 7,
                    From = new NativeCode("Caf\u00e9"),
                    To = new NativeCode("Fin"),
                });

            await seed.SaveChangesAsync(cancellationToken);
        }

        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var scope = context
            .Graph<NativeConvertedGraph>()
            .InGraph(7)
            .Structural();

        // Act
        var result = await scope
            .ReachableFrom(new[] { new NativeCode("CAFE"), new NativeCode("Caf\u00e9") })
            .ToListAsync(cancellationToken);

        var population = await scope
            .Nodes
            .Where(node => node.Key == new NativeCode("FIN"))
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(
            new NativeCode("Fin"),
            Assert.Single(result)
                .Key);

        Assert.Equal(
            new NativeCode("Fin"),
            Assert.Single(population)
                .Key);

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task ToListAsync_Host_JoinAndExplicitEntityProjectionKeepFiltersAndNoTracking(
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
                model.HasGraph<NativeDirectedGraph>(graph =>
                    graph.Nodes<NativeNode>(node => node.HasEntity(row => row)));
            },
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

        var host = context
            .Set<NativeNode>()
            .AsNoTracking()
            .Where(row => row.Enabled)
            .Select(row => new
            {
                row.Id,
                row.Payload,
            });

        // Act
        var joined = await scope
            .Nodes
            .Join(
                host,
                node => node.Key,
                row => row.Id,
                (node, row) => new
                {
                    node.Key,
                    row.Payload,
                })
            .Where(row => row.Key > 3)
            .OrderBy(row => row.Key)
            .ToListAsync(cancellationToken);

        var entities = await scope
            .Nodes
            .Where(node => node.Key == 6)
            .SelectEntities<NativeNode>()
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(new long[] { 4, 5, 6 }, joined.Select(row => row.Key));
        Assert.Equal(
            6,
            Assert.Single(entities)
                .Id);

        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task ToListAsync_BinarySixteenByteMapping_PreservesShortValuesInVisibleHiddenAndEntityOutputs(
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
                model
                    .Entity<BinaryOutputNode>()
                    .ToTable("BinaryOutputNodes")
                    .UseStorageEngine("InnoDB")
                    .HasKey(row => row.Id);

                model
                    .Entity<BinaryOutputNode>()
                    .Property(row => row.Id)
                    .ValueGeneratedNever();

                model
                    .Entity<BinaryOutputNode>()
                    .Property(row => row.Bytes)
                    .HasColumnType("varbinary(16)");

                model.HasGraph<BinaryOutputGraph>(graph =>
                {
                    graph
                        .HasIdentity("native.binary.output")
                        .IsDirected();

                    graph.Instances<NativeGraphInstance>(instance => instance.HasGraphKey(row => row.Id));
                    graph.Nodes<BinaryOutputNode>(node => node
                        .HasGraphKey(row => row.GraphId)
                        .HasNodeKey(row => row.Id)
                        .HasEntity(row => row)
                        .DefaultOrder(order => order.Ascending(row => row.Bytes)));
                });
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        byte[][] original = [[128, 0], [0], [255], [1, 0]];

        await using (var seed = database.CreateContext())
        {
            seed.Add(new NativeGraphInstance { Id = 7 });

            for (var index = 0; index < original.Length; index++)
            {
                seed.Add(
                    new BinaryOutputNode
                    {
                        Id = index + 1,
                        GraphId = 7,
                        Bytes = original[index],
                    });
            }

            await seed.SaveChangesAsync(cancellationToken);
        }

        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var scope = context
            .Graph<BinaryOutputGraph>()
            .InGraph(7)
            .Structural();

        var query = scope
            .Nodes
            .Join(
                context
                    .Set<BinaryOutputNode>()
                    .AsNoTracking(),
                node => node.Key,
                row => row.Id,
                (_, row) => row.Bytes)
            .OrderBy(bytes => bytes);

        // Act
        var visible = await query.ToListAsync(cancellationToken);
        var entities = await scope
            .Nodes
            .SelectEntities<BinaryOutputNode>()
            .OrderBy(row => row.Id)
            .ToListAsync(cancellationToken);

        var first = await scope
            .Nodes
            .Select(node => node.Key)
            .ToPageAsync(new GraphPageRequest.Offset(0, 2), cancellationToken);

        var imported = scope
            .Nodes
            .Select(node => node.Key)
            .ImportPosition(first.After!.Export());

        var second = await scope
            .Nodes
            .Select(node => node.Key)
            .ToPageAsync(new GraphPageRequest.Seek(imported, SeekDirection.Forward, 2), cancellationToken);

        // Assert
        Assert.Equal(s_expectedString0001008000Ff, visible.Select(Convert.ToHexString));
        Assert.Equal(original.Select(Convert.ToHexString), entities.Select(row => Convert.ToHexString(row.Bytes)));
        Assert.Equal(new long[] { 2, 4 }, first.Items);
        Assert.Equal(new long[] { 1, 3 }, second.Items);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task ToListAsync_InstalledResultFrontiers_UseScopedRowsAndLeaveNoTemporaryOrOwnedRows(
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
                model.HasGraph<NativeDirectedGraph>(graph => graph.UseInstalledWorksets("NativeSet"));
            },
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

        var layout = scope.Binding.Descriptor.Workset;
        using var observation = database.Probe.Observe();

        // Act
        var pairs = await scope
            .ConnectionsFrom(node => node.Key == 1 || node.Key == 3)
            .OrderBy(pair => pair.Source.Key)
            .ThenBy(pair => pair.Target.Key)
            .ToListAsync(cancellationToken);

        var count = await scope.Nodes.LongCountAsync(cancellationToken);
        var remaining = await context
            .Set<Dictionary<string, object>>(layout.OwnerEntityName)
            .LongCountAsync(cancellationToken);

        // Assert
        Assert.Equal(6, pairs.Count);
        Assert.Equal(6, count);
        Assert.Equal(0, remaining);
        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql.Contains(
                "CREATE TEMPORARY TABLE",
                StringComparison.Ordinal));

        Assert.Contains(
            database.Probe.Commands,
            command => command.Sql.Contains(
                    "NativeSetResultNext",
                    StringComparison.Ordinal)
                && command.Sql.StartsWith("INSERT INTO", StringComparison.Ordinal));

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task GenerateModel_CompiledInstalledModel_ReconstructsRealResultRolesAndExecutesNativeSets(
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
                model.HasGraph<NativeDirectedGraph>(graph => graph.UseInstalledWorksets("CompiledSet"));
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await GraphDirectReadTests.SeedLiteralAsync(database, cancellationToken);
        await using var ordinary = database.CreateContext();
        await using var services = GraphWorksetModelTests.DesignServices(ordinary);
        using var compiler = new GraphCompilerDriver();
        var options = new CompiledModelCodeGenerationOptions
        {
            ContextType = typeof(NativeContext),
            ModelNamespace = "Doka.Graph.NativeSet.Generated",
            Language = "C#",
            UseNullableReferenceTypes = true,
        };

        var design = ordinary.GetService<IDesignTimeModel>()
            .Model;

        // Act
        var generated = services
            .GetRequiredService<ICompiledModelCodeGeneratorSelector>()
            .Select(options)
            .GenerateModel(design, options);

        var compilation = await compiler.CompileAsync(
            generated.ToDictionary(file => file.Path, file => file.Code),
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: cancellationToken);

        var generatedType = compilation
            .Load()
            .GetTypes()
            .Single(type => typeof(IModel).IsAssignableFrom(type)
                && type.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static) is not null);

        var model = (IModel)generatedType.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)!
            .GetValue(null)!;

        await using var restored = database.CreateContext(model: model);
        await using var transaction = await restored.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var scope = restored
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural();

        var pairs = await scope
            .ConnectionsFrom(node => node.Key == 1)
            .OrderBy(pair => pair.Target.Key)
            .ToListAsync(cancellationToken);

        var nodes = await scope.Nodes.LongCountAsync(cancellationToken);
        var layout = scope.Binding.Descriptor.Workset;
        var owners = await restored
            .Set<Dictionary<string, object>>(layout.OwnerEntityName)
            .LongCountAsync(cancellationToken);

        // Assert
        Assert.Equal(0, compilation.ExitCode);
        Assert.Same(model, restored.Model);
        Assert.Equal(
            ordinary.Model.FindAnnotation("Doka:Graph:Manifest")!.Value,
            model.FindAnnotation("Doka:Graph:Manifest")!.Value);

        Assert.Equal(new long[] { 2, 3, 4, 5 }, pairs.Select(pair => pair.Target.Key));
        Assert.Equal(6, nodes);
        Assert.Equal(0, owners);
        Assert.Equal(3, layout.InstalledResultEntities.Count());
        Assert.Equal(
            typeof(int),
            layout
                .RequireResult(scope.Binding.Descriptor)
                .FindProperty("Direct")!.ClrType);

        Assert.All(
            layout.InstalledResultEntities,
            role => Assert.Equal(
                typeof(int),
                role.FindProperty("Direct")!.ClrType));

        Assert.Equal(s_expectedBoolTrueTrueFalseFalse, pairs.Select(pair => pair.IsDirect));
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task ToListAsync_InstalledResultSchemaDrift_RejectsWithoutATemporaryFallback(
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
                model.HasGraph<NativeDirectedGraph>(graph => graph.UseInstalledWorksets("NativeSet"));
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await GraphDirectReadTests.SeedLiteralAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await context.Database.ExecuteSqlRawAsync(
            "ALTER TABLE `NativeSetResultNext` MODIFY `K0` bigint NOT NULL DEFAULT 0",
            cancellationToken);

        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var scope = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural();

        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(() => scope.Nodes.ToListAsync(cancellationToken));
        var hostCount = await context
            .Set<NativeNode>()
            .LongCountAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.UnsupportedCombination,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.Equal(6, hostCount);
        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql.Contains(
                "CREATE TEMPORARY TABLE",
                StringComparison.Ordinal));

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task ToListAsync_OutputAndTraversalGraphKeys_KeepActualNativeInstanceEquality(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model =>
            {
                model
                    .Entity<AliasInstance>()
                    .ToTable("AliasInstances")
                    .UseStorageEngine("InnoDB")
                    .HasKey(row => row.Id);

                model
                    .Entity<AliasInstance>()
                    .Property(row => row.Id)
                    .HasMaxLength(64)
                    .UseCollation("utf8mb4_general_ci");

                model
                    .Entity<AliasNode>()
                    .ToTable("AliasNodes")
                    .UseStorageEngine("InnoDB")
                    .HasKey(row => row.Id);

                model
                    .Entity<AliasNode>()
                    .Property(row => row.Id)
                    .ValueGeneratedNever();

                model
                    .Entity<AliasNode>()
                    .Property(row => row.GraphId)
                    .HasMaxLength(64)
                    .UseCollation("utf8mb4_general_ci");

                model.HasGraph<AliasGraph>(graph =>
                {
                    graph
                        .HasIdentity("native.alias.output")
                        .IsDirected();

                    graph.Instances<AliasInstance>(instance => instance.HasGraphKey(row => row.Id));
                    graph.Nodes<AliasNode>(node => node
                        .HasGraphKey(row => row.GraphId)
                        .HasNodeKey(row => row.Id));
                });
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using (var seed = database.CreateContext())
        {
            seed.Add(new AliasInstance { Id = "alpha" });
            seed.Add(
                new AliasNode
                {
                    Id = 1,
                    GraphId = "alpha",
                });

            await seed.SaveChangesAsync(cancellationToken);
        }

        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var scope = context
            .Graph<AliasGraph>()
            .InGraph("ALPHA")
            .Structural();

        // Act
        var population = await scope
            .Nodes
            .Where(node => node.Graph.Key == "aLpHa")
            .ToListAsync(cancellationToken);

        var reachable = await scope
            .WhereTraversalNodes(node => node.Graph.Key == "aLpHa")
            .ReachableFrom(1)
            .IncludingAnchor()
            .Where(node => node.Graph.Key == "aLpHa")
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(
            1,
            Assert.Single(population)
                .Key);

        Assert.Equal(
            "ALPHA",
            Assert.Single(population)
                .Graph.Key);

        Assert.Equal(
            1,
            Assert.Single(reachable)
                .Key);

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    private static Action<ModelBuilder> CacheModel(
        bool installed
    ) => model =>
    {
        NativeGraphDefinitions.ConfigureScalar(model);

        if (installed)
        {
            model.HasGraph<NativeDirectedGraph>(graph => graph.UseInstalledWorksets("CacheSet"));
        }
    };

    private static NativeContext CacheContext(
        NativeDatabase database,
        Action<ModelBuilder> configure
    )
    {
        var options = new DbContextOptionsBuilder<NativeContext>();
        database.ConfigureAutomaticOptions(options, pooling: false, reset: true);

        // WHY: This same-context test requires a controlled default query-cache lifetime. A shared
        // bounded cache can evict entries while unrelated model fixtures execute concurrently.
        // Only cross-context service-provider reuse is disabled; compiled-query caching stays enabled.
        options.EnableServiceProviderCaching(false);
        var context = new NativeContext(options.Options)
        {
            Configuration = configure,
            EngineVersion = database.Target.ServerVersion,
        };

        database.TrackContext(context);

        return context;
    }

    private static GraphQuery<long> CacheQuery(
        NativeContext context
    )
    {
        var scope = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural();

        return scope
            .Nodes
            .WhereExists(scope.ReachableFrom(1), (node, reached) => node.Key == reached.Key)
            .Select(node => node.Key)
            .OrderBy(key => key);
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class AliasGraph : GraphAccess<string, long>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class AliasInstance
    {
        public string Id { get; set; } = "";
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class AliasNode
    {
        public long Id { get; set; }
        public string GraphId { get; set; } = "";
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class BinaryOutputGraph : GraphAccess<long, long>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class BinaryOutputNode
    {
        public long Id { get; set; }
        public long GraphId { get; set; }
        public byte[] Bytes { get; set; } = [];
    }
}
