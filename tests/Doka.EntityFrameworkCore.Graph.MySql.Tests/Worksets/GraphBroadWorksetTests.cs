namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Checks full native workset equality when node identities or graph scopes cannot form B-tree keys.</summary>
public sealed class GraphBroadWorksetTests
{
    private static readonly string[] s_expectedStringOperationIdSequence = new[] { "OperationId", "Sequence" };
    private static readonly string[] s_expectedStringOperationIdG0Sequence = new[] { "OperationId", "G0", "Sequence" };
    private readonly GraphDatabaseFixture _fixture;

    /// <summary>Initializes the service with the borrowed Host context.</summary>
    /// <param name="fixture">The selected native database fixture.</param>
    public GraphBroadWorksetTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Gets temporary and installed layouts for narrow and unbounded graph scopes.</summary>
    public static TheoryData<string, bool, bool> Cases
    {
        get
        {
            var cases = new TheoryData<string, bool, bool>();

            foreach (var target in MariaDbTarget.Selected())
            {
                foreach (var installed in new[] { false, true })
                {
                    cases.Add(target.Alias, installed, false);
                    cases.Add(target.Alias, installed, true);
                }
            }

            return cases;
        }
    }

    /// <summary>Gets separate budget and cancellation failures for each native workset layout.</summary>
    public static TheoryData<string, bool, bool, bool> FailureCases
    {
        get
        {
            var cases = new TheoryData<string, bool, bool, bool>();

            foreach (var target in MariaDbTarget.Selected())
            {
                foreach (var installed in new[] { false, true })
                {
                    foreach (var broadScope in new[] { false, true })
                    {
                        cases.Add(target.Alias, installed, broadScope, false);
                        cases.Add(target.Alias, installed, broadScope, true);
                    }
                }
            }

            return cases;
        }
    }

    /// <summary>Preserves complete native identities, first sequences and operation-local cleanup.</summary>
    /// <param name="target">The native database target.</param>
    /// <param name="installed">Whether worksets use explicitly installed tables.</param>
    /// <param name="broadScope">Whether the graph scope also requires an operation-only physical key.</param>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task NativeRowwiseAdmissionKeepsLongDistinctKeysAliasesAndSequenceOwnership(
        string target,
        bool installed,
        bool broadScope
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, installed, broadScope),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: token);

        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            token);

        var sortLength = await ScalarAsync(context, "SELECT @@max_sort_length AS `Value`", token);
        var values = Values(sortLength);
        var binding = GraphBinding.Create(
            context,
            broadScope
                ? typeof(BroadScopeGraph)
                : typeof(BroadNodeGraph));

        var execution = new GraphExecutionScope(new GraphQueryOptions { MaxRetainedSearchStates = 1000 }, token);
        await using var session = await MySqlGraphSession.OpenAsync(binding, execution, true, token);
        object graph = broadScope
            ? values.Graph
            : 7L;

        object otherGraph = broadScope
            ? values.OtherGraph
            : 8L;

        using var observation = database.Probe.Observe();

        // Act
        await using var workset = await OpenAsync(session, graph, installed, token);
        var native = (MySqlGraphWorkset<string>)workset;
        var primary = await PrimaryAsync(context, native.VisitedTable, token);
        await workset.SeedAsync(values.Start, token);
        var added = await workset.AddNextBatchAsync(
            new[]
            {
                values.StartAlias,
                values.Middle,
                values.Middle.ToUpperInvariant(),
                values.End,
                values.End,
            },
            token);

        var initial = await GraphTemporaryWorksetTests.DrainAsync(workset, 2, token);
        var advanced = await workset.AdvanceAsync(token);
        string[] frontier;
        long first;
        long last;

        using (var portion = await workset.ReadCurrentAsync(8, token))
        {
            frontier = portion!.Nodes.ToArray();
            first = portion.FirstSequence;
            last = portion.LastSequence;
        }

        var eof = await workset.ReadCurrentAsync(8, token);
        var cycle = await workset.AddNextBatchAsync(new[] { values.Start, values.Middle, values.End }, token);
        var complete = await workset.AdvanceAsync(token);
        var stored = await GraphSetLookupTests.RowsAsync(
            context,
            "SELECT `Sequence`,HEX(`K0`) AS `Key`"
            + (broadScope
                ? ",HEX(`G0`) AS `Scope`"
                : "")
            + " FROM "
            + native.VisitedTable
            + " WHERE "
            + native.ScopePredicate()
            + " ORDER BY `Sequence`",
            native.ScopeParameters(),
            token);

        await using var foreign = installed
            ? await OpenAsync(session, otherGraph, true, token)
            : null;

        string[] ownerPrimary = [];
        string[] ownerForeignKey = [];

        if (installed)
        {
            ownerPrimary = await PrimaryAsync(context, "`BroadOwner`", token);
            ownerForeignKey = (await GraphSetLookupTests.RowsAsync(
                    context,
                    "SELECT COLUMN_NAME AS `Column` FROM information_schema.KEY_COLUMN_USAGE "
                    + "WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME='BroadVisited' "
                    + "AND REFERENCED_TABLE_NAME='BroadOwner' ORDER BY ORDINAL_POSITION",
                    [],
                    token))
                .Select(row => (string)row["Column"]!)
                .ToArray();

            await foreign!.SeedAsync(values.Start, token);
        }

        await workset.DisposeAsync();
        var afterOne = installed
            ? await ScalarAsync(
                context,
                "SELECT COUNT(*) AS `Value` FROM `BroadVisited`",
                token)
            : 0;

        var foreignScope = installed && broadScope
            ? await GraphSetLookupTests.RowsAsync(
                context,
                "SELECT HEX(`G0`) AS `Scope` FROM `BroadOwner`",
                [],
                token)
            : [];

        if (foreign is not null)
        {
            await foreign.DisposeAsync();
        }

        var remaining = installed
            ? await RemainingAsync(context, token)
            : 0;

        var commands = database.Probe.Commands;

        // Assert
        Assert.True(values.PrefixLength > sortLength);
        Assert.Equal(
            broadScope
                ? s_expectedStringOperationIdSequence
                : s_expectedStringOperationIdG0Sequence,
            primary);

        Assert.Equal(2, added);
        Assert.Equal(new[] { values.Start }, initial);
        Assert.True(advanced);
        Assert.Equal(new[] { values.Middle, values.End }, frontier);
        Assert.Equal(3, first);
        Assert.Equal(5, last);
        Assert.Null(eof);
        Assert.Equal(0, cycle);
        Assert.False(complete);
        Assert.Equal(
            new[] { values.Start, values.Middle, values.End }.Select(value =>
                Convert.ToHexString(Encoding.UTF8.GetBytes(value))),
            stored.Select(row => (string)row["Key"]!));

        Assert.Equal(
            new long[] { 1, 3, 5 },
            stored.Select(row =>
                Convert.ToInt64(row["Sequence"], CultureInfo.InvariantCulture)));

        Assert.Contains(
            commands,
            command => command.Sql.StartsWith(
                    "SELECT EXISTS (SELECT 1 FROM",
                    StringComparison.Ordinal)
                && command.Sql.Contains(") OR EXISTS (SELECT 1 FROM", StringComparison.Ordinal));

        Assert.DoesNotContain(
            commands,
            command => command.Sql.Contains(
                "ON DUPLICATE KEY UPDATE",
                StringComparison.Ordinal));

        if (installed)
        {
            var scope = broadScope
                ? new[] { "OperationId" }
                : new[] { "OperationId", "G0" };

            Assert.Equal(scope, ownerPrimary);
            Assert.Equal(scope, ownerForeignKey);
            Assert.Equal(1, afterOne);
            Assert.Equal(0, remaining);
            Assert.DoesNotContain(
                commands,
                command => command.Sql.StartsWith(
                    "CREATE TEMPORARY TABLE",
                    StringComparison.Ordinal));
        }
        else
        {
            Assert.Equal(
                3,
                commands.Count(command => command.Sql.StartsWith(
                    "CREATE TEMPORARY TABLE",
                    StringComparison.Ordinal)));

            Assert.Equal(
                3,
                commands.Count(command => command.Sql.StartsWith(
                    "DROP TEMPORARY TABLE",
                    StringComparison.Ordinal)));
        }

        if (broadScope)
        {
            var expected = Convert.ToHexString(Encoding.UTF8.GetBytes(values.Graph));
            Assert.All(stored, row => Assert.Equal(expected, row["Scope"]));

            if (installed)
            {
                Assert.Equal(
                    Convert.ToHexString(Encoding.UTF8.GetBytes(values.OtherGraph)),
                    Assert
                        .Single(foreignScope)["Scope"]);
            }
        }

        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.All(commands, command => Assert.Equal(0, command.OpenReadersAtStart));
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    /// <summary>Preserves native duplicate proofs and cleanup at budget or cancellation boundaries.</summary>
    /// <param name="target">The native database target.</param>
    /// <param name="installed">Whether worksets use explicitly installed tables.</param>
    /// <param name="broadScope">Whether the graph scope is also unbounded.</param>
    /// <param name="cancel">Whether the operation fails through cancellation instead of its state budget.</param>
    [Theory]
    [MemberData(nameof(FailureCases))]
    public async Task BroadWorksetBudgetAndCancellationFailuresPreserveCleanup(
        string target,
        bool installed,
        bool broadScope,
        bool cancel
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, installed, broadScope),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: token);

        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            token);

        var values = Values(await ScalarAsync(context, "SELECT @@max_sort_length AS `Value`", token));
        var binding = GraphBinding.Create(
            context,
            broadScope
                ? typeof(BroadScopeGraph)
                : typeof(BroadNodeGraph));

        var execution = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxRetainedSearchStates = cancel
                    ? 1000
                    : installed
                        ? 5
                        : 4,
            },
            token);

        await using var session = await MySqlGraphSession.OpenAsync(binding, execution, true, token);
        await using var workset = await OpenAsync(
            session,
            broadScope
                ? values.Graph
                : 7L,
            installed,
            token);

        await workset.SeedAsync(values.Start, token);
        using var canceled = new CancellationTokenSource();
        using var observation = database.Probe.Observe();

        // Act
        long? duplicate = null;
        Exception? failure;

        if (cancel)
        {
            canceled.Cancel();
            failure = await Record.ExceptionAsync(async () => await workset.ReadCurrentAsync(1, canceled.Token));
        }
        else
        {
            duplicate = await workset.AddNextBatchAsync(new[] { values.StartAlias }, token);
            failure = await Record.ExceptionAsync(async () =>
                await workset.AddNextBatchAsync(new[] { values.Middle }, token));
        }

        var beforeCleanup = database.Probe.Commands;
        await workset.DisposeAsync();
        var remaining = installed
            ? await RemainingAsync(context, token)
            : 0;

        // Assert
        if (cancel)
        {
            Assert.Equal(
                canceled.Token,
                Assert.IsAssignableFrom<OperationCanceledException>(failure)
                    .CancellationToken);
        }
        else
        {
            Assert.Equal(0, duplicate);
            Assert.Equal(
                GraphBudgetKind.RetainedSearchStates,
                Assert.IsType<GraphBudgetExceededException>(failure)
                    .Budget);
        }

        Assert.DoesNotContain(
            beforeCleanup,
            command => Regex.IsMatch(
                command.Sql,
                @"^\s*(INSERT|UPDATE|DELETE)\b",
                RegexOptions.IgnoreCase));

        Assert.Equal(0, remaining);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    /// <summary>Executes the public DB-workset route against native CI keys, cycles and foreign graph scopes.</summary>
    /// <param name="target">The native database target.</param>
    /// <param name="installed">Whether public traversal uses installed worksets.</param>
    /// <param name="broadScope">Whether graph scopes require operation-only physical ownership.</param>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task PublicCanReachPreservesBroadNativeIdentityAndMatchesTheReferenceRoute(
        string target,
        bool installed,
        bool broadScope
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, installed, broadScope),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: token);

        var values = await SeedAsync(database, broadScope, token);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            token);

        // Act
        List<Dictionary<string, object?>> graphEquality = [];

        if (broadScope)
        {
            var scopeMapping = context.Model.FindEntityType(typeof(BroadInstance))!
                .FindProperty(nameof(BroadInstance.Scope))!.GetRelationalTypeMapping();

            graphEquality = await GraphSetLookupTests.RowsAsync(
                context,
                "SELECT `StorageId`,(`Scope`=@alias) AS `Equal` FROM `BroadGraphs` ORDER BY `StorageId`",
                [new MySqlGraphParameter("alias", scopeMapping, values.GraphAlias, false)],
                token);
        }

        var result = broadScope
            ? await PublicAsync(
                database,
                context
                    .Graph<BroadScopeGraph>()
                    .InGraph(values.GraphAlias)
                    .Structural(),
                values,
                token)
            : await PublicAsync(
                database,
                context
                    .Graph<BroadNodeGraph>()
                    .InGraph(7L)
                    .Structural(),
                values,
                token);

        var foreign = broadScope
            ? await context
                .Graph<BroadScopeGraph>()
                .InGraph(values.OtherGraph)
                .Structural()
                .WithQueryOptions(new GraphQueryOptions { MaxExaminedTransitions = 1000 })
                .CanReachAsync(values.Start, values.End, token)
            : await context
                .Graph<BroadNodeGraph>()
                .InGraph(8L)
                .Structural()
                .WithQueryOptions(new GraphQueryOptions { MaxExaminedTransitions = 1000 })
                .CanReachAsync(values.Start, values.End, token);

        var remaining = installed
            ? await RemainingAsync(context, token)
            : 0;

        // Assert
        if (broadScope)
        {
            Assert.Equal(
                new[] { (1L, true), (2L, false) },
                graphEquality.Select(row =>
                    (Convert.ToInt64(row["StorageId"], CultureInfo.InvariantCulture),
                        Convert.ToBoolean(row["Equal"], CultureInfo.InvariantCulture))));
        }

        Assert.True(result.Forward);
        Assert.True(result.Reverse);
        Assert.True(result.Self);
        Assert.False(result.Isolated);
        Assert.Equal(result.Forward, result.Reference);
        Assert.False(foreign);
        Assert.DoesNotContain(
            result.Commands,
            command => command
                .Sql
                .TrimStart()
                .StartsWith("WITH RECURSIVE", StringComparison.OrdinalIgnoreCase));

        Assert.Contains(
            result.Commands,
            command => command.Sql.StartsWith(
                    "SELECT EXISTS (SELECT 1 FROM",
                    StringComparison.Ordinal)
                && command.Sql.Contains(") OR EXISTS (SELECT 1 FROM", StringComparison.Ordinal));

        Assert.Equal(
            installed,
            result.Commands.Any(command => command.Sql.StartsWith(
                "INSERT INTO `BroadOwner`",
                StringComparison.Ordinal)));

        Assert.Equal(
            !installed,
            result.Commands.Any(command => command.Sql.StartsWith(
                "CREATE TEMPORARY TABLE",
                StringComparison.Ordinal)));

        Assert.Equal(0, remaining);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    private static async Task<PublicResult> PublicAsync<TGraphKey>(
        NativeDatabase database,
        GraphScope<TGraphKey, string, SimpleEdgeKey<string>> scope,
        Inputs values,
        CancellationToken token
    )
        where TGraphKey : notnull
    {
        scope = scope.WithQueryOptions(new GraphQueryOptions { MaxExaminedTransitions = 1000 });
        using var observation = database.Probe.Observe();
        var forward = await scope.CanReachAsync(values.StartAlias, values.End, token);
        var reverse = await scope.CanReachAsync(values.End, values.Start, token);
        var isolated = await scope.CanReachAsync(values.Start, values.Isolated, token);
        var self = await scope.CanReachAsync(values.StartAlias, values.Start, token);
        var commands = database.Probe.Commands;
        var request = scope.CreateRequest(GraphStructuralOperation.Reachability, values.StartAlias, values.End, false);
        var executor = (MySqlGraphQueryExecutor)request.Binding.ResolveExecutor();
        var reference = await executor.ReferenceReachabilityAsync(request, token);

        return new PublicResult(forward, reverse, isolated, self, reference, commands);
    }

    private static async Task<Inputs> SeedAsync(
        NativeDatabase database,
        bool broadScope,
        CancellationToken token
    )
    {
        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(token);
        var values = Values(await ScalarAsync(context, "SELECT @@max_sort_length AS `Value`", token));

        if (broadScope)
        {
            context.AddRange(
                new BroadInstance
                {
                    StorageId = 1,
                    Scope = values.Graph,
                },
                new BroadInstance
                {
                    StorageId = 2,
                    Scope = values.OtherGraph,
                });
        }
        else
        {
            context.AddRange(new NativeGraphInstance { Id = 7 }, new NativeGraphInstance { Id = 8 });
        }

        long nodeId = 0;
        long edgeId = 0;

        foreach (var graph in new[] { 7L, 8L })
        {
            var graphScope = graph == 7
                ? values.Graph
                : values.OtherGraph;

            foreach (var node in new[] { values.Start, values.Middle, values.End, values.Isolated })
            {
                context.Add(
                    new BroadNode
                    {
                        StorageId = ++nodeId,
                        GraphId = graph,
                        Scope = graphScope,
                        Id = node,
                    });
            }

            var edges = graph == 7
                ? new[]
                {
                    (values.Start, values.Start),
                    (values.Start, values.Middle),
                    (values.Middle, values.Start),
                    (values.Middle, values.End),
                    (values.End, values.Middle),
                }
                : new[] { (values.Start, values.Start) };

            foreach (var (from, to) in edges)
            {
                context.Add(
                    new BroadEdge
                    {
                        StorageId = ++edgeId,
                        GraphId = graph,
                        Scope = graphScope,
                        From = from,
                        To = to,
                    });
            }
        }

        await context.SaveChangesAsync(token);

        return values;
    }

    private static void Configure(
        ModelBuilder model,
        bool installed,
        bool broadScope
    )
    {
        model
            .HasCharSet("utf8mb4")
            .UseCollation("utf8mb4_unicode_ci");

        model
            .Entity<BroadNode>()
            .ToTable("BroadNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<BroadNode>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<BroadNode>()
            .Property(row => row.Id)
            .IsRequired()
            .HasColumnType("longtext");

        model
            .Entity<BroadNode>()
            .Property(row => row.Scope)
            .IsRequired()
            .HasColumnType("longtext");

        model
            .Entity<BroadEdge>()
            .ToTable("BroadEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<BroadEdge>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<BroadEdge>()
            .Property(row => row.From)
            .IsRequired()
            .HasColumnType("longtext");

        model
            .Entity<BroadEdge>()
            .Property(row => row.To)
            .IsRequired()
            .HasColumnType("longtext");

        model
            .Entity<BroadEdge>()
            .Property(row => row.Scope)
            .IsRequired()
            .HasColumnType("longtext");

        if (broadScope)
        {
            model
                .Entity<BroadInstance>()
                .ToTable("BroadGraphs")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.StorageId);

            model
                .Entity<BroadInstance>()
                .Property(row => row.StorageId)
                .ValueGeneratedNever();

            model
                .Entity<BroadInstance>()
                .Property(row => row.Scope)
                .IsRequired()
                .HasColumnType("longtext");

            model.HasGraph<BroadScopeGraph>(graph =>
            {
                graph
                    .HasIdentity("native.broad.scope")
                    .IsDirected()
                    .AllowSelfEdges();

                graph.Instances<BroadInstance>(instance => instance
                    .HasGraphKey(row => row.Scope)
                    .WhereSource(row => row.StorageId > 0));

                graph.Nodes<BroadNode>(node => node
                    .HasGraphKey(row => row.Scope)
                    .HasNodeKey(row => row.Id)
                    .WhereSource(row => row.StorageId > 0)
                    .DefaultOrder(order => order.Ascending(row => row.Id)));

                graph.Edges<BroadEdge>(edge => edge
                    .HasGraphKey(row => row.Scope)
                    .HasSource(row => row.From)
                    .HasTarget(row => row.To)
                    .WhereSource(row => row.StorageId > 0));

                if (installed)
                {
                    graph.UseInstalledWorksets("Broad");
                }
            });
        }
        else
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

            model.HasGraph<BroadNodeGraph>(graph =>
            {
                graph
                    .HasIdentity("native.broad.nodes")
                    .IsDirected()
                    .AllowSelfEdges();

                graph.Instances<NativeGraphInstance>(instance => instance.HasGraphKey(row => row.Id));
                graph.Nodes<BroadNode>(node => node
                    .HasGraphKey(row => row.GraphId)
                    .HasNodeKey(row => row.Id)
                    .WhereSource(row => row.StorageId > 0)
                    .DefaultOrder(order => order.Ascending(row => row.Id)));

                graph.Edges<BroadEdge>(edge => edge
                    .HasGraphKey(row => row.GraphId)
                    .HasSource(row => row.From)
                    .HasTarget(row => row.To)
                    .WhereSource(row => row.StorageId > 0));

                if (installed)
                {
                    graph.UseInstalledWorksets("Broad");
                }
            });
        }
    }

    private static ValueTask<GraphWorkset<string>> OpenAsync(
        MySqlGraphSession session,
        object graph,
        bool installed,
        CancellationToken token
    ) => installed
        ? MySqlGraphInstalledWorkset<string>.CreateAsync(session, graph, token)
        : MySqlGraphTemporaryWorkset<string>.CreateAsync(session, graph, token);

    private static Inputs Values(
        long sortLength
    )
    {
        var prefix = new string('q', checked((int)sortLength + 64));

        return new Inputs(
            prefix.Length,
            prefix + "caf\u00e9",
            prefix.ToUpperInvariant() + "CAFE",
            prefix + "beta",
            prefix + "gamma",
            prefix + "isolated",
            prefix + "scop\u00e9-a",
            prefix.ToUpperInvariant() + "SCOPE-A",
            prefix + "scope\u00e9-b");
    }

    private static async Task<string[]> PrimaryAsync(
        NativeContext context,
        string address,
        CancellationToken token
    ) =>
        (await GraphSetLookupTests.RowsAsync(context, "SHOW INDEX FROM " + address, [], token))
        .Where(row => Equals(row["Key_name"], "PRIMARY"))
        .OrderBy(row => Convert.ToInt32(row["Seq_in_index"], CultureInfo.InvariantCulture))
        .Select(row => (string)row["Column_name"]!)
        .ToArray();

    private static Task<long> RemainingAsync(
        NativeContext context,
        CancellationToken token
    ) => ScalarAsync(
        context,
        "SELECT (SELECT COUNT(*) FROM `BroadOwner`)+(SELECT COUNT(*) FROM `BroadVisited`)"
        + "+(SELECT COUNT(*) FROM `BroadCurrent`)+(SELECT COUNT(*) FROM `BroadNext`) AS `Value`",
        token);

    private static async Task<long> ScalarAsync(
        NativeContext context,
        string sql,
        CancellationToken token
    ) =>
        Convert.ToInt64(
            (await GraphSetLookupTests.RowsAsync(context, sql, [], token))
            .Single()["Value"],
            CultureInfo.InvariantCulture);

    private sealed record Inputs(
        int PrefixLength,
        string Start,
        string StartAlias,
        string Middle,
        string End,
        string Isolated,
        string Graph,
        string GraphAlias,
        string OtherGraph
    );

    private sealed record PublicResult(
        bool Forward,
        bool Reverse,
        bool Isolated,
        bool Self,
        bool Reference,
        IReadOnlyList<NativeCommandObservation> Commands
    );

    /// <summary>Declares full text node identities in an ordinary numeric graph scope.</summary>
    public sealed class BroadNodeGraph : GraphAccess<long, string>;

    /// <summary>Declares full text graph scopes and node identities independently of physical locators.</summary>
    public sealed class BroadScopeGraph : GraphAccess<string, string>;

    /// <summary>Supplies an independent numeric locator for a complete native graph scope.</summary>
    public sealed class BroadInstance : INativeHostEntity
    {
        /// <summary>Gets or sets the physical host locator.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the complete native graph scope.</summary>
        public string Scope { get; set; } = string.Empty;
    }

    /// <summary>Retains full text canonical identities behind independent numeric host locators.</summary>
    public sealed class BroadNode : INativeHostEntity
    {
        /// <summary>Gets or sets the physical host locator.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the ordinary numeric graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the complete native text graph scope.</summary>
        public string Scope { get; set; } = string.Empty;

        /// <summary>Gets or sets the complete native node identity.</summary>
        public string Id { get; set; } = string.Empty;
    }

    /// <summary>Stores full native endpoint identities without a prefix or surrogate graph identity.</summary>
    public sealed class BroadEdge : INativeHostEntity
    {
        /// <summary>Gets or sets the physical host locator.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the ordinary numeric graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the complete native text graph scope.</summary>
        public string Scope { get; set; } = string.Empty;

        /// <summary>Gets or sets the complete source identity.</summary>
        public string From { get; set; } = string.Empty;

        /// <summary>Gets or sets the complete target identity.</summary>
        public string To { get; set; } = string.Empty;
    }
}
