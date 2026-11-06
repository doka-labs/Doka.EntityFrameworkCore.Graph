namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Qualifies real existential and native composed-basis consumers on the joint provider.</summary>
public sealed partial class GraphSetCandidateTests
{
    private static readonly int[] s_expectedInt12 = new[] { 1, 2 };
    private static readonly int[] s_expectedInt01 = new[] { 0, 1 };
    private static readonly int[] s_expectedInt11 = new[] { 1, 1 };
    private static readonly string[] s_expectedStringValueVALUE = new[] { "value  ", "VALUE" };
    private readonly GraphDatabaseFixture _fixture;
    private readonly ITestOutputHelper _output;

    public GraphSetCandidateTests(
        GraphDatabaseFixture fixture,
        ITestOutputHelper output
    )
    {
        _fixture = fixture;
        _output = output;
    }

    public static TheoryData<string> Targets => GraphDirectReadTests.SelectedTargets;

    public static IEnumerable<object[]> Cases()
    {
        foreach (var target in MariaDbTarget.Selected())
        {
            yield return [target.Alias, false];
            yield return [target.Alias, true];
        }
    }

    public static IEnumerable<object[]> IdentityCases()
    {
        foreach (var target in MariaDbTarget.Selected())
        {
            yield return [target.Alias, false, false];
            yield return [target.Alias, true, false];
            yield return [target.Alias, false, true];
            yield return [target.Alias, true, true];
        }
    }

    [Theory]
    [MemberData(nameof(IdentityCases))]
    public async Task CompositeNativeOriginsKeepScopeTypeCollationAndInstalledOwnership(
        string target,
        bool candidate,
        bool installed
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model =>
            {
                NativeGraphDefinitions.ConfigureComposite(model);
                model
                    .Entity<NativeCompositeNode>()
                    .Property(row => row.Local)
                    .UseCollation("utf8mb4_unicode_ci");

                model
                    .Entity<NativeCompositeEdge>()
                    .Property(row => row.FromLocal)
                    .UseCollation("utf8mb4_unicode_ci");

                model
                    .Entity<NativeCompositeEdge>()
                    .Property(row => row.ToLocal)
                    .UseCollation("utf8mb4_unicode_ci");

                if (installed)
                {
                    model.HasGraph<NativeCompositeGraph>(graph => graph.UseInstalledWorksets("CandidateSet"));
                }
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: token);

        await using var host = database.CreateContext();

        foreach (var tenant in new long[] { 1, 2 })
        {
            host.Add(
                new NativeCompositeInstance
                {
                    Tenant = tenant,
                    Graph = 7,
                });

            foreach (var key in new[]
                {
                    new NativeNodeKey(1, "member"),
                    new NativeNodeKey(2, "member"),
                    new NativeNodeKey(9, "Alpha"),
                    new NativeNodeKey(9, "Beta"),
                    new NativeNodeKey(9, "Gamma"),
                })
            {
                host.Add(
                    new NativeCompositeNode
                    {
                        Tenant = tenant,
                        Graph = 7,
                        Kind = key.Kind,
                        Local = key.Local,
                    });
            }
        }

        foreach (var edge in new[]
            {
                (1, "member", 2, "member"),
                (2, "member", 9, "Alpha"),
                (1, "member", 9, "Beta"),
                (2, "member", 9, "Gamma"),
            })
        {
            host.Add(
                new NativeCompositeEdge
                {
                    Tenant = 1,
                    Graph = 7,
                    FromKind = edge.Item1,
                    FromLocal = edge.Item2,
                    ToKind = edge.Item3,
                    ToLocal = edge.Item4,
                });
        }

        await host.SaveChangesAsync(token);
        host.ChangeTracker.Clear();
        await using var transaction = await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        var scope = host
            .Graph<NativeCompositeGraph>()
            .InGraph(new NativeScopeKey(1, 7))
            .Structural()
            .WithQueryOptions(
                new GraphQueryOptions
                {
                    Algorithms = new GraphAlgorithmOptions
                    {
                        ExistentialStrategy = candidate
                            ? GraphExistentialStrategy.CommonReverse
                            : GraphExistentialStrategy.PairRelation,
                    },
                });

        var pairs = scope
            .ConnectionsFrom(node => node.Key.Kind < 9)
            .Where(pair => pair.Target.Key.Kind == 9
                && (pair.Target.Key.Local == "ALPHA"
                    || pair.Target.Key.Local == "BETA"
                    || pair.Target.Key.Local == "GAMMA"));

        // Act
        var origins = await scope
            .Nodes
            .WhereExists(
                pairs,
                (node, pair) => node.Key.Kind == pair.Source.Key.Kind
                    && node.Key.Local == pair.Source.Key.Local)
            .Select(node => node.Key.Kind)
            .ToListAsync(token);

        var empty = await host
            .Graph<NativeCompositeGraph>()
            .InGraph(new NativeScopeKey(2, 7))
            .Structural()
            .ConnectionsFrom(_ => true)
            .LongCountAsync(token);

        // Assert
        Assert.Equal(s_expectedInt12, origins.Order());
        Assert.Equal(0L, empty);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task NativeCommonReverseExistenceMatchesPairReferenceWithOutputAndHostFilters(
        string target,
        bool candidate
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: token);

        await GraphDirectReadTests.SeedLiteralAsync(database, token);
        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        var scope = Scope(host, candidate);
        var pairs = scope
            .ConnectionsFrom(node => node.Key <= 4)
            .Where(pair => pair.Target.Key == 4);

        var source = scope.Host(
            host
                .Set<NativeNode>()
                .AsNoTracking()
                .Where(node => node.GraphId == 7));

        // Act
        var origins = await source
            .GraphWhereExists(pairs, (row, pair) => row.Id == pair.Source.Key)
            .Select(row => row.Id)
            .ToListAsync(token);

        var output = await scope
            .Nodes
            .WhereExists(pairs, (node, pair) => node.Key == pair.Source.Key)
            .Select(node => node.Key)
            .ToListAsync(token);

        var directFallback = await source
            .GraphWhereExists(
                pairs,
                (row, pair) => row.Id == pair.Source.Key && pair.IsDirect)
            .Select(row => row.Id)
            .ToListAsync(token);

        // Assert
        Assert.Equal(new long[] { 1, 2, 3 }, origins.Order());
        Assert.Equal(origins.Order(), output.Order());
        Assert.Equal(2L, Assert.Single(directFallback));
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task NativeComposedScalarBasisRetainsCountSeekAndDuplicateProjectionValues(
        string target,
        bool candidate
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: token);

        await GraphDirectReadTests.SeedLiteralAsync(database, token);
        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        var scope = Scope(host, candidate);
        var query = scope
            .Nodes
            .Join(
                host
                    .Set<NativeNode>()
                    .AsNoTracking()
                    .Where(row => row.GraphId == 7),
                node => node.Key,
                row => row.Id,
                (node, row) => new
                {
                    node.Key,
                    row.Enabled,
                })
            .Where(row => row.Key != 3)
            .OrderBy(row => row.Key == 2
                ? (long?)null
                : row.Key)
            .Select(row => row.Enabled
                ? 1
                : 0);

        // Act
        var first = await query.ToPageAsync(new GraphPageRequest.Offset(0, 2, true), token);
        var second = await query.ToPageAsync(
            new GraphPageRequest.Seek(
                query.ImportPosition(first.After!.Export()),
                SeekDirection.Forward,
                2,
                true),
            token);

        var previous = await query.ToPageAsync(
            new GraphPageRequest.Seek(
                second.Before,
                SeekDirection.Backward,
                2),
            token);

        var empty = await query.ToPageAsync(new GraphPageRequest.Offset(long.MaxValue, 0, true), token);

        // Assert
        Assert.Equal(s_expectedInt01, first.Items);
        Assert.Equal(s_expectedInt11, second.Items);
        Assert.Equal(first.Items, previous.Items);
        Assert.Equal(5L, first.TotalCount);
        Assert.Equal(5L, second.TotalCount);
        Assert.Empty(empty.Items);
        Assert.Equal(5L, empty.TotalCount);
        Assert.NotEqual(
            first
                .PositionAt(0)
                .Export(),
            first
                .PositionAt(1)
                .Export());

        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task NativeTextualBasisPreservesUnicodeCollationAndExactTrailingSpaces(
        string target,
        bool candidate
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model =>
            {
                NativeGraphDefinitions.ConfigureScalar(model);
                model
                    .Entity<NativeNode>()
                    .Property(row => row.Payload)
                    .HasColumnType("varchar(80)")
                    .UseCollation("utf8mb4_unicode_ci");
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: token);

        await GraphDirectReadTests.SeedLiteralAsync(database, token);
        await using var host = database.CreateContext();
        await host.Database.ExecuteSqlRawAsync(
            "UPDATE `NativeNodes` SET `Payload` = 'value  ' WHERE `GraphId` = 7 AND `Id` = 1",
            token);

        await host.Database.ExecuteSqlRawAsync(
            "UPDATE `NativeNodes` SET `Payload` = 'VALUE' WHERE `GraphId` = 7 AND `Id` = 2",
            token);

        await using var transaction = await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        var scope = Scope(host, candidate);
        var query = scope
            .Nodes
            .Join(
                host
                    .Set<NativeNode>()
                    .AsNoTracking()
                    .Where(row => row.GraphId == 7),
                node => node.Key,
                row => row.Id,
                (node, row) => new
                {
                    node.Key,
                    row.Payload,
                })
            .OrderBy(row => row.Payload)
            .Select(row => row.Payload);

        // Act
        var page = await query.ToPageAsync(new GraphPageRequest.Offset(4, 2, true), token);

        // Assert
        Assert.Equal(s_expectedStringValueVALUE, page.Items);
        Assert.Equal(6L, page.TotalCount);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ComposedBasisRetainsAnAlreadyEstablishedHostSnapshotAfterAnotherCommit(
        string target,
        bool candidate
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: token);

        await GraphDirectReadTests.SeedLiteralAsync(database, token);
        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        _ = await host
            .Set<NativeNode>()
            .Where(row => row.GraphId == 7)
            .LongCountAsync(token);

        await using var competing = database.CreateContext();
        await competing.Database.ExecuteSqlRawAsync(
            "UPDATE `NativeNodes` SET `Enabled` = 1 WHERE `GraphId` = 7 AND `Id` = 2",
            token);

        var scope = Scope(host, candidate);
        var query = scope
            .Nodes
            .Join(
                host
                    .Set<NativeNode>()
                    .AsNoTracking()
                    .Where(row => row.GraphId == 7),
                node => node.Key,
                row => row.Id,
                (node, row) => new
                {
                    node.Key,
                    row.Enabled,
                })
            .Where(row => row.Key == 2)
            .Select(row => row.Enabled
                ? 1
                : 0);

        // Act
        var page = await query.ToPageAsync(new GraphPageRequest.Offset(0, 1, true), token);
        var current = await competing
            .Set<NativeNode>()
            .AsNoTracking()
            .Where(row => row.GraphId == 7 && row.Id == 2)
            .Select(row => row.Enabled)
            .SingleAsync(token);

        // Assert
        Assert.Equal(0, Assert.Single(page.Items));
        Assert.Equal(1L, page.TotalCount);
        Assert.True(current);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(Targets))]
    public async Task NativeBasisBudgetFailureReleasesBothOwnerAndActualStoredCopy(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: token);

        await GraphDirectReadTests.SeedLiteralAsync(database, token);
        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        await using var read = ReadContext(host, new GraphQueryOptions { MaxRetainedSearchStates = 4 }, token);
        var source = host
            .Set<NativeNode>()
            .AsNoTracking()
            .Where(row => row.GraphId == 7);

        Expression<Func<NativeNode, long>> id = row => row.Id;
        var relation = GraphQueryRelation.Create(source, id, [new GraphQueryOrder(id, false)]);

        // Act
        var failure = await Record.ExceptionAsync(async () =>
            await GraphQueryPageBasis<long>.TryOpenAsync(relation, read, token));

        var retained = read.Execution.RetainedRecords;
        var ordinaryCount = await source.LongCountAsync(token);

        // Assert
        Assert.Equal(
            GraphBudgetKind.RetainedSearchStates,
            Assert.IsType<GraphBudgetExceededException>(failure)
                .Budget);

        Assert.Equal(0, retained);
        Assert.Equal(6L, ordinaryCount);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(Targets))]
    public async Task NativeBasisRejectsChangedHostTransactionAndReportsSessionDiscard(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: token);

        await GraphDirectReadTests.SeedLiteralAsync(database, token);
        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        await using var read = ReadContext(host, new GraphQueryOptions { MaxRetainedSearchStates = 100 }, token);
        var source = host
            .Set<NativeNode>()
            .AsNoTracking()
            .Where(row => row.GraphId == 7);

        Expression<Func<NativeNode, long>> id = row => row.Id;
        var relation = GraphQueryRelation.Create(source, id, [new GraphQueryOrder(id, false)]);
        var basis = await GraphQueryPageBasis<long>.TryOpenAsync(relation, read, token)
            ?? throw new InvalidOperationException("The native Int64 result basis must qualify before this control.");

        await transaction.RollbackAsync(token);

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            await foreach (var row in basis.ReadAsync(new GraphPageRequest.Offset(0, 1), null, token))
            {
                _ = row;
            }
        });

        var cleanup = await Record.ExceptionAsync(async () => await basis.DisposeAsync());

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.SessionChanged,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        var incomplete = Assert.IsType<AggregateException>(cleanup);
        var state = Assert.IsType<GraphQueryException>(incomplete.InnerExceptions[0]);
        Assert.Equal(GraphQueryFailureReason.CleanupRequiresHostAbort, state.Reason);
        Assert.Equal(true, state.Data["RequiresHostAbort"]);
        Assert.Equal(true, state.Data["RequiresSessionDiscard"]);
        Assert.Equal(0, read.Execution.RetainedRecords);
    }

    private static GraphQueryReadContext ReadContext(
        NativeContext host,
        GraphQueryOptions options,
        CancellationToken token
    )
    {
        var read = new GraphQueryReadContext(options, token);
        read.PageBasisPlatform = new GraphQueryPageBasisPlatform(
            host,
            read.Execution,
            selected => read.Execution.Checkpoint(selected),
            static selected => selected.ThrowIfCancellationRequested(),
            static (name, select) => "CREATE TEMPORARY TABLE "
                + name
                + " ENGINE=InnoDB ROW_FORMAT=DYNAMIC AS "
                + select,
            static name => "DROP TEMPORARY TABLE " + name,
            static name => "SELECT COUNT(*) FROM " + name,
            canCopyDirect: static _ => false,

            // WHY: This owner-only control freshly creates ordinary scalar tables with no generated columns.
            canRepeatHostRows: static (_, _) => ValueTask.FromResult(true));

        return read;
    }

    private static GraphScope<long, long, SimpleEdgeKey<long>> Scope(
        NativeContext host,
        bool candidate
    ) =>
        host
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .WithQueryOptions(
                new GraphQueryOptions
                {
                    Algorithms = new GraphAlgorithmOptions
                    {
                        ExistentialStrategy = candidate
                            ? GraphExistentialStrategy.CommonReverse
                            : GraphExistentialStrategy.PairRelation,
                        ResultBasisStrategy = candidate
                            ? GraphResultBasisStrategy.Shared
                            : GraphResultBasisStrategy.Direct,
                    },
                });
}
