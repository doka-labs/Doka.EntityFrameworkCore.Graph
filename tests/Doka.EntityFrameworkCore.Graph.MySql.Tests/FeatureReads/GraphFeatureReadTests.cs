namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Exercises bounded feature reads under the actual structural session and native owner equality.</summary>
public sealed class GraphFeatureReadTests
{
    private readonly GraphDatabaseFixture _fixture;

    public GraphFeatureReadTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Runs directly scoped and inherited-owner representations on each selected native server.</summary>
    public static TheoryData<string, bool> Cases
    {
        get
        {
            var result = new TheoryData<string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                result.Add(target.Alias, false);
                result.Add(target.Alias, true);
            }

            return result;
        }
    }

    /// <summary>Joins every rule and rule-local exception with its actual page owner in bounded batches.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task OpenOwnedRecurrences_MultiOwnerRulesAndExceptions_KeepNativePageCorrespondence(
        string target,
        bool scoped
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, scoped, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var request = Request(context);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 4096 },
            cancellationToken);

        await using var source = new MySqlGraphReadSource<FeatureScope, string, string>(request);
        await source.InitializeAsync(execution, cancellationToken);
        IGraphFeatureReadSource<string> features = source.Features(execution, cancellationToken);
        var edge = Find(request, typeof(FeatureEdge));
        var rule = Find(request, typeof(FeatureRule));
        var exception = Find(request, typeof(FeatureExclusion));
        using var originals = features.Open(edge, []);
        using var owners = await originals.ReadAsync(128, cancellationToken);
        Assert.NotNull(owners);
        using var observation = database.Probe.Observe();

        // Act
        using var rules = features.OpenOwnedRecurrences(rule, owners);
        using var rulePage = await rules.ReadAsync(128, cancellationToken);
        Assert.NotNull(rulePage);
        using var exceptions = features.OpenOwned(
            exception,
            rulePage,
            Roles(exception, GraphRoleKind.ValidityStart, GraphRoleKind.ValidityEnd));

        using var exceptionPage = await exceptions.ReadAsync(128, cancellationToken);
        Assert.NotNull(exceptionPage);
        var commands = database
            .Probe
            .Commands
            .Where(command => command.Kind == "reader"
                && command.Sql.Contains("FeatureRules", StringComparison.Ordinal)
                && !command.Sql.Contains("information_schema", StringComparison.OrdinalIgnoreCase))
            .ToArray();

        // Assert
        Assert.Equal(24, owners.Count);
        Assert.Equal(24, rulePage.Count);
        Assert.Equal(Enumerable.Range(0, 24), rulePage.Rows.Select(row => row.OwnerOrdinal));
        Assert.Equal(24, exceptionPage.Count);
        Assert.Equal(Enumerable.Range(0, 24), exceptionPage.Rows.Select(row => row.OwnerOrdinal));
        Assert.All(
            rulePage.Rows,
            row =>
            {
                Assert.Equal(2, row.Values.Length);
                Assert.IsType<GraphRecurrence.UtcPeriodic>(row.Values[0]);
                Assert.False(Assert.IsType<bool>(row.Values[1]));
            });

        Assert.All(exceptionPage.Rows, row => Assert.Equal(2, row.Values.Length));
        Assert.Equal(4, commands.Length);
        Assert.All(commands, command => Assert.True(command.HasTransaction));
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Throws<GraphQueryException>(() => features.Open(exception, []));
    }

    /// <summary>Preserves repeated target occurrences through the native node and window owner joins.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ReadAsync_RepeatedTargetFactsAndChildren_KeepEachOriginalEdgeOrdinal(
        string target,
        bool scoped
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, scoped, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var request = Request(context);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 4096 },
            cancellationToken);

        await using var source = new MySqlGraphReadSource<FeatureScope, string, string>(request);
        await source.InitializeAsync(execution, cancellationToken);
        IGraphFeatureReadSource<string> features = source.Features(execution, cancellationToken);
        var node = Find(request, typeof(FeatureNode));
        var window = Find(request, typeof(FeatureWindow));
        await using var edges = await source.OpenFeatureEdgesAsync(
            "alpha",
            GraphTraversalDirection.Forward,
            static _ => [],
            execution,
            cancellationToken);

        using var observation = database.Probe.Observe();

        using var arcs = await edges.ReadAsync(cancellationToken);
        var originals = edges.CurrentFeatures;
        Assert.NotNull(originals);
        using var targets = features.OpenTargets(originals, node, [], "alpha", GraphTraversalDirection.Forward);
        using var targetPage = await targets.ReadAsync(128, cancellationToken);
        Assert.NotNull(targetPage);
        using var windows = features.OpenOwned(
            window,
            targetPage,
            Roles(window, GraphRoleKind.ValidityStart, GraphRoleKind.ValidityEnd));

        // Act
        using var windowPage = await windows.ReadAsync(128, cancellationToken);

        // Assert
        Assert.NotNull(windowPage);
        Assert.NotNull(arcs);
        Assert.Equal(24, arcs.Count);
        Assert.Equal(24, targetPage.Count);
        Assert.All(targetPage.Rows, row => Assert.Equal("Beta", row.Key));
        Assert.Equal(Enumerable.Range(0, 24), targetPage.Rows.Select(row => row.OwnerOrdinal));
        Assert.Equal(24, windowPage.Count);
        Assert.Equal(Enumerable.Range(0, 24), windowPage.Rows.Select(row => row.OwnerOrdinal));
        Assert.All(windowPage.Rows, row => Assert.Equal(new DateTime(2026, 1, 1), row.Values[0]));
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);

    }

    /// <summary>Rejects a dependent window read after its already-consumed owner page has been released.</summary>
    /// <param name="target">The database engine profile selected for this isolated case.</param>
    /// <param name="scoped">Whether the definition uses an explicitly mapped graph-instance key.</param>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ReadAsync_DisposedTargetPage_RejectsOwnedWindowRead(
        string target,
        bool scoped
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, scoped, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var request = Request(context);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 4096 },
            cancellationToken);

        await using var source = new MySqlGraphReadSource<FeatureScope, string, string>(request);
        await source.InitializeAsync(execution, cancellationToken);
        IGraphFeatureReadSource<string> features = source.Features(execution, cancellationToken);
        var node = Find(request, typeof(FeatureNode));
        var window = Find(request, typeof(FeatureWindow));
        await using var edges = await source.OpenFeatureEdgesAsync(
            "alpha",
            GraphTraversalDirection.Forward,
            static _ => [],
            execution,
            cancellationToken);

        using var observation = database.Probe.Observe();

        using var arcs = await edges.ReadAsync(cancellationToken);
        var originals = edges.CurrentFeatures;
        Assert.NotNull(originals);
        using var targets = features.OpenTargets(originals, node, [], "alpha", GraphTraversalDirection.Forward);
        using var targetPage = await targets.ReadAsync(128, cancellationToken);
        Assert.NotNull(targetPage);
        using var windows = features.OpenOwned(
            window,
            targetPage,
            Roles(window, GraphRoleKind.ValidityStart, GraphRoleKind.ValidityEnd));

        using var windowPage = await windows.ReadAsync(128, cancellationToken);
        Assert.NotNull(windowPage);

        // Act
        // WHY: Release the target page before checking that its dependent feature-window cursor rejects further
        // reads.
        // ReSharper disable once DisposeOnUsingVariable
        targetPage.Dispose();
        var failure = await Record.ExceptionAsync(async () => await windows.ReadAsync(128, cancellationToken));

        // Assert
        Assert.IsType<ObjectDisposedException>(failure);
    }

    /// <summary>Ordinary structural reads never activate mapped recurrence, window or duration reads.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task OpenEdgesAsync_StructuralEdges_DoNotReadOptionalFeatureSources(
        string target,
        bool scoped
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, scoped, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var request = Request(context);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 4096 },
            cancellationToken);

        await using var source = new MySqlGraphReadSource<FeatureScope, string, string>(request);
        await source.InitializeAsync(execution, cancellationToken);
        using var observation = database.Probe.Observe();

        // Act
        await using var edges = await source.OpenEdgesAsync(
            "alpha",
            GraphTraversalDirection.Forward,
            execution,
            cancellationToken);

        using var batch = await edges.ReadAsync(cancellationToken);

        // Assert
        Assert.NotNull(batch);
        Assert.Equal(24, batch.Count);
        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql.Contains(
                    "FeatureRules",
                    StringComparison.Ordinal)
                || command.Sql.Contains("FeatureWindows", StringComparison.Ordinal)
                || command.Sql.Contains("FeatureDurations", StringComparison.Ordinal));

        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Composes actual temporal receipts while rejecting an unrelated same-context SQL root.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ToListAsync_TemporalResultReceipts_PreserveNativeCompositionWithoutAcceptingUnknownHostSql(
        string target,
        bool scoped
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, scoped, cancellationToken);
        await using var context = database.CreateContext();
        var epoch = new DateTime(
            2026,
            1,
            1,
            0,
            0,
            0,
            DateTimeKind.Utc);

        context.Add(
            new FeatureWindow
            {
                Tenant = 1,
                Graph = 7,
                Owner = "ALPHA",
                FromUtc = epoch,
                UntilUtc = epoch.AddHours(1),
            });

        await context.SaveChangesAsync(cancellationToken);
        context.ChangeTracker.Clear();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var view = context
            .Graph<FeatureGraph>()
            .InGraph(new FeatureScope(1, 7))
            .AsOf(epoch.AddMinutes(5));

        var unknownHost = context
            .Set<FeatureNode>()
            .FromSqlRaw("SELECT * FROM `FeatureNodes`")
            .AsNoTracking();

        var joined = view.Nodes.Join(
            unknownHost,
            node => node.Key,
            row => row.Id,
            (node, row) => new
            {
                node.Key,
                row.StorageId,
            });

        // Act
        var reached = await view
            .ReachableFrom("alpha")
            .ToListAsync(cancellationToken);

        var failure = await Record.ExceptionAsync(async () => await joined.ToListAsync(cancellationToken));

        // Assert
        Assert.Equal(
            "Beta",
            Assert.Single(reached)
                .Key);

        Assert.Equal(
            GraphQueryFailureReason.QualificationUndetermined,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    private static GraphReadRequest<FeatureScope, string, string> Request(
        DbContext context
    )
    {
        var host = GraphBinding.Create(context, typeof(FeatureGraph));
        var graph = new GraphReference<FeatureScope>(host.ReferenceDomain, new FeatureScope(1, 7));
        var execution = new GraphExecutionBinding<FeatureScope>(host, graph, null);

        return new GraphReadRequest<FeatureScope, string, string>(execution, true, [], [], [], []);
    }

    private static GraphSourceDescriptor Find(
        GraphReadRequest<FeatureScope, string, string> request,
        Type type
    ) => request.Binding.Descriptor.Sources.Single(source => source.Metadata.ClrType == type);

    private static GraphRoleDescriptor[] Roles(
        GraphSourceDescriptor source,
        params GraphRoleKind[] kinds
    ) => source
        .Roles
        .Where(role => kinds.Contains(role.Kind))
        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    private async Task<NativeDatabase> CreateAsync(
        string target,
        bool scoped,
        CancellationToken cancellationToken
    )
    {
        var database = await _fixture.CreateDatabaseAsync(
            target,
            model => GraphFeatureOwnerIndexModel.Configure(model, scoped),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        try
        {
            await using var context = database.CreateContext();
            var start = new DateTime(
                2026,
                1,
                1,
                0,
                0,
                0,
                DateTimeKind.Utc);

            context.AddRange(
                new FeatureInstance
                {
                    Tenant = 1,
                    Graph = 7,
                },
                new FeatureInstance
                {
                    Tenant = 1,
                    Graph = 8,
                });

            context.AddRange(
                new FeatureNode
                {
                    Tenant = 1,
                    Graph = 7,
                    Id = "Alpha",
                },
                new FeatureNode
                {
                    Tenant = 1,
                    Graph = 7,
                    Id = "Beta",
                },
                new FeatureNode
                {
                    Tenant = 1,
                    Graph = 8,
                    Id = "Alpha",
                },
                new FeatureNode
                {
                    Tenant = 1,
                    Graph = 8,
                    Id = "Beta",
                });

            context.Add(
                new FeatureWindow
                {
                    Tenant = 1,
                    Graph = 7,
                    Owner = "BETA",
                    FromUtc = start,
                    UntilUtc = start.AddHours(1),
                });

            for (var index = 0; index < 24; index++)
            {
                var id = "edge-" + index.ToString("D2", CultureInfo.InvariantCulture);
                context.Add(
                    new FeatureEdge
                    {
                        Tenant = 1,
                        Graph = 7,
                        Id = id,
                        From = "ALPHA",
                        To = "beta",
                    });

                context.Add(
                    new FeatureRule
                    {
                        Tenant = 1,
                        Graph = 7,
                        Owner = id.ToUpperInvariant(),
                        Id = 100 + index,
                        FromUtc = start,
                        UntilUtc = start.AddHours(1),
                    });

                context.Add(
                    new FeatureExclusion
                    {
                        Tenant = 1,
                        Graph = 7,
                        Rule = 100 + index,
                        FromUtc = start.AddMinutes(10),
                        UntilUtc = start.AddMinutes(20),
                    });
            }

            context.Add(
                new FeatureEdge
                {
                    Tenant = 1,
                    Graph = 8,
                    Id = scoped
                        ? "edge-00"
                        : "outside",
                    From = "ALPHA",
                    To = "beta",
                });

            context.Add(
                new FeatureRule
                {
                    Tenant = 1,
                    Graph = 8,
                    Owner = scoped
                        ? "EDGE-00"
                        : "outside",
                    Id = scoped
                        ? 100
                        : 500,
                    FromUtc = start,
                    UntilUtc = start.AddHours(1),
                });

            context.Add(
                new FeatureExclusion
                {
                    Tenant = 1,
                    Graph = 8,
                    Rule = scoped
                        ? 100
                        : 500,
                    FromUtc = start,
                    UntilUtc = start.AddHours(1),
                });

            await context.SaveChangesAsync(cancellationToken);

            return database;
        }
        catch
        {
            await database.DisposeAsync();

            throw;
        }
    }
}
