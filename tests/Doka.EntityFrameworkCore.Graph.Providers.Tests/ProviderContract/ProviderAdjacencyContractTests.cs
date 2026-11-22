namespace Doka.Graph.Providers.Tests;

/// <summary>Checks actual derived reads, corruption detection and explicit native rebuild recovery.</summary>
public sealed class ProviderAdjacencyContractTests
{
    private readonly ProviderDatabaseFixture _fixture;

    public ProviderAdjacencyContractTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Invalid stored ordinals remain captured Graph corruption rather than indexing failures.</summary>
    [Theory]
    [InlineData("sqlite", false)]
    [InlineData("sqlite", true)]
    [InlineData("sqlite-memory", false)]
    [InlineData("sqlite-memory", true)]
    public async Task ValidateAsync_InvalidStoredOrientation_IsReportedBeforeTupleComparison(
        string target,
        bool validation
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(database, host, cancellationToken, ProviderSeed.Edge(11, 1, 4));
        await using var transaction =
            await host.Database.BeginTransactionAsync(ProviderTarget.MutationIsolation, cancellationToken);

        var helper = host.GetService<ISqlGenerationHelper>();
        var arc = host
            .Model
            .GetEntityTypes()
            .Single(entity => entity.GetTableName() == "ProviderAdjacencyMultiArc");

        var update = $$"""
            UPDATE {{
                helper.DelimitIdentifier(arc.GetTableName()!, arc.GetSchema())
            }}
            SET {{helper.DelimitIdentifier("Orientation")}} = 2
            WHERE {{helper.DelimitIdentifier("L0")}} = 11
            """;

        Exception? primary = null;

        await host.Database.ExecuteSqlRawAsync("PRAGMA ignore_check_constraints = ON", cancellationToken);

        try
        {
            var updatedRows = await host.Database.ExecuteSqlRawAsync(update, cancellationToken);
            var graph = ProviderSeed
                .Scope(host)
                .WithQueryOptions(
                    new GraphQueryOptions
                    {
                        MaxExaminedTransitions = 100000,
                    });

            GraphValidationReport<long, long, long>? report = null;
            Exception? failure = null;

            // Act
            if (validation)
            {
                report = await graph
                    .Maintenance()
                    .ValidateAsync(
                        new GraphValidationOptions { Areas = GraphValidationAreas.ConfiguredDerivedStructures },
                        cancellationToken);
            }
            else
            {
                failure = await Record.ExceptionAsync(() => graph
                    .Mutations()
                    .Edge(11)
                    .RemoveAsync(cancellationToken));
            }

            var retained = await host
                .Edges
                .AsNoTracking()
                .AnyAsync(edge => edge.Id == 11, cancellationToken);

            // Assert
            Assert.Equal(1, updatedRows);
            if (validation)
            {
                var actual = Assert.IsType<GraphValidationReport<long, long, long>>(report);
                Assert.False(actual.IsValid);
                Assert.Contains(actual.FindingCounts,
                    count => count.Code is GraphValidationCode.DerivedState && count.Count.Value > 0);
            }
            else
            {
                Assert.Equal(GraphMutationRejectionReason.StateInvariantViolation,
                    Assert.IsType<GraphMutationRejectedException>(failure)
                        .Reason);

                Assert.NotNull(GraphFailures.Inspect(failure));
            }

            Assert.True(retained);
            Assert.Same(transaction, host.Database.CurrentTransaction);
        }
        catch (Exception failure)
        {
            primary = failure;
        }
        finally
        {
            try
            {
                await host.Database.ExecuteSqlRawAsync("PRAGMA ignore_check_constraints = OFF", CancellationToken.None);
            }
            catch (Exception cleanup)
            {
                primary = primary is null
                    ? cleanup
                    : new AggregateException(primary, cleanup);
            }
        }

        if (primary is not null)
        {
            ExceptionDispatchInfo
                .Capture(primary)
                .Throw();
        }
    }

    /// <summary>Both pair paths and transitive result sets consume maintained native arcs.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ShortestAsync_MaintainedAdjacency_IsConsumedByPairAndSetReads(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var seed = database.CreateContext();
        await ProviderSeed.InitializeAsync(
            database,
            seed,
            cancellationToken,
            ProviderSeed.Edge(11, 1, 2),
            ProviderSeed.Edge(12, 2, 4));

        var probe = new Reads();
        await using var host = database.CreateContext<ProviderContext>(options => new ProviderContext(
            new DbContextOptionsBuilder<ProviderContext>(options).AddInterceptors(probe)
                .Options));

        await using var transaction =
            await host.Database.BeginTransactionAsync(database.Target.ReadIsolation, cancellationToken);

        // Act
        var path = await ProviderSeed
            .Scope(host)
            .PathsBetween(1, 4)
            .ShortestAsync(cancellationToken);

        var pairCommands = probe.Commands.ToArray();
        probe.Commands.Clear();
        var reached = await ProviderSeed
            .Scope(host)
            .ReachableFrom(1)
            .ToListAsync(cancellationToken);

        var setCommands = probe.Commands.ToArray();

        // Assert
        Assert.Equal(new long[] { 11, 12 }, path.Path!.Select(step => step.Edge.Key));
        Assert.Equal(
            new long[] { 2, 4 },
            reached
                .Select(node => node.Key)
                .Order());

        Assert.Contains(pairCommands, UsesOriginalAndArcs);
        Assert.Contains(setCommands, UsesOriginalAndArcs);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>Inspection remains observational and destructive mutations retain missing-coverage evidence.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ValidateAsync_MissingDerivedArc_IsReportedAndRejectedBeforeOriginalDeletion(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(database, host, cancellationToken, ProviderSeed.Edge(11, 1, 4));
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        await RemoveArcAsync(host, 11, cancellationToken);

        // Act
        var report = await ProviderSeed
            .Scope(host)
            .Maintenance()
            .ValidateAsync(
                new GraphValidationOptions
                {
                    Areas = GraphValidationAreas.ConfiguredDerivedStructures,
                    MaximumFindings = 0,
                },
                cancellationToken);

        var failure = await Record.ExceptionAsync(() => ProviderSeed
            .Writer(host)
            .Edge(11)
            .RemoveAsync(cancellationToken));

        var original = await host
            .Edges
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        var remaining = await CountArcsAsync(host, cancellationToken);

        // Assert
        Assert.False(report.IsValid);
        Assert.Empty(report.Findings);
        Assert.True(report.FindingsTruncated);
        Assert.True(report.TotalFindingCount.Value > 0);
        Assert.Contains(
            report.FindingCounts,
            count => count.Code is GraphValidationCode.DerivedState
                && count.Count.Value > 0);

        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.Equal(11L, original.Id);
        Assert.Equal(0L, remaining);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>Explicit rebuild repairs the derived relation while preserving authoritative Host rows.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task RebuildAsync_Explicit_RebuildRepairsMissingArcsWithoutReplacingOriginals(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(
            database,
            host,
            cancellationToken,
            ProviderSeed.Edge(11, 1, 2),
            ProviderSeed.Edge(12, 2, 4));

        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        await RemoveArcAsync(host, 11, cancellationToken);
        var before = await host
            .Edges
            .AsNoTracking()
            .OrderBy(row => row.Id)
            .Select(row => new
            {
                row.Id,
                row.Source,
                row.Target,
                row.Label,
            })
            .ToListAsync(cancellationToken);

        // Act
        var receipt = await ProviderSeed
            .Scope(host)
            .Maintenance()
            .RebuildAsync(cancellationToken);

        var report = await ProviderSeed
            .Scope(host)
            .Maintenance()
            .ValidateAsync(cancellationToken);

        var after = await host
            .Edges
            .AsNoTracking()
            .OrderBy(row => row.Id)
            .Select(row => new
            {
                row.Id,
                row.Source,
                row.Target,
                row.Label,
            })
            .ToListAsync(cancellationToken);

        var path = await ProviderSeed
            .Scope(host)
            .PathsBetween(1, 4)
            .ShortestAsync(cancellationToken);

        // Assert
        Assert.Equal(before, after);
        Assert.True(report.IsValid);
        Assert.NotEmpty(receipt.Targets);
        Assert.Equal(GraphRebuildMode.WritePaused, receipt.Mode);
        Assert.Equal(new long[] { 11, 12 }, path.Path!.Select(step => step.Edge.Key));
        Assert.Empty(host.ChangeTracker.Entries());
    }

    /// <summary>
    /// Compares the same committed originals through independently mapped maintained and direct paths.
    /// </summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task BeginTransactionAsync_MaintainedAndDirectReferencePaths_ReturnTheSameReachability(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(
            database,
            host,
            cancellationToken,
            ProviderSeed.Edge(11, 1, 2),
            ProviderSeed.Edge(12, 2, 4),
            ProviderSeed.Edge(13, 4, 1),
            ProviderSeed.Edge(14, 1, 3));

        var directProbe = new Reads();
        await using var direct = database.CreateContext<DirectContext>(options => new DirectContext(
            new DbContextOptionsBuilder<DirectContext>(options).AddInterceptors(directProbe)
                .Options));

        // Act
        List<NodeReference<long, long>> maintained;

        await using (
            await host.Database.BeginTransactionAsync(database.Target.ReadIsolation, cancellationToken))
        {
            maintained = await ProviderSeed
                .Scope(host)
                .ReachableFrom(1)
                .ToListAsync(cancellationToken);
        }

        List<NodeReference<long, long>> reference;

        await using (await direct.Database.BeginTransactionAsync(
            database.Target.ReadIsolation,
            cancellationToken))
        {
            reference = await direct
                .Graph<DirectGraph>()
                .InGraph(1L)
                .ReachableFrom(1)
                .ToListAsync(cancellationToken);
        }

        // Assert
        Assert.Equal(
            new long[] { 2, 3, 4 },
            maintained
                .Select(node => node.Key)
                .Order());

        Assert.Equal(
            maintained
                .Select(node => node.Key)
                .Order(),
            reference
                .Select(node => node.Key)
                .Order());

        Assert.DoesNotContain(
            directProbe.Commands,
            sql => sql.Contains("ProviderAdjacency", StringComparison.Ordinal));

        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Empty(direct.ChangeTracker.Entries());
    }

    /// <summary>Exercises real compact maps, reciprocal arcs and restrict-dependent removal with wide keys.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task AddNodeAsync_WideKeys_PreserveCompactAllocatorsAndUndirectedOrientationLifetimes(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = database.CreateContext<WideContext>(options => new WideContext(options));
        await host.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var graph = host
            .Graph<WideGraph>()
            .InGraph(1L);

        await graph
            .Maintenance()
            .RebuildAsync(cancellationToken);

        var writer = graph.Mutations();
        var first = Guid.Parse("00000000-0000-0000-0000-000000000001");
        var second = Guid.Parse("00000000-0000-0000-0000-000000000002");
        var third = Guid.Parse("00000000-0000-0000-0000-000000000003");
        var undirected = Guid.Parse("10000000-0000-0000-0000-000000000001");
        var directed = Guid.Parse("10000000-0000-0000-0000-000000000002");

        // Act
        await writer.AddNodeAsync(first, cancellationToken);
        await writer.AddNodeAsync(second, cancellationToken);
        await writer.AddNodeAsync(third, cancellationToken);
        await writer.AddNamedEdgeAsync(undirected,
            new EdgeInput<Guid>(first, second, EdgeKind.Undirected),
            cancellationToken);

        await writer.AddNamedEdgeAsync(directed,
            new EdgeInput<Guid>(second, third, EdgeKind.Directed),
            cancellationToken);

        var before = await graph
            .ReachableFrom(second)
            .ToListAsync(cancellationToken);

        await writer
            .Edge(undirected)
            .RemoveAsync(cancellationToken);

        await writer
            .Node(first)
            .RemoveAsync(cancellationToken);

        var after = await graph
            .ReachableFrom(second)
            .ToListAsync(cancellationToken);

        var report = await graph
            .Maintenance()
            .ValidateAsync(cancellationToken);

        var nodeMap = host
            .Model
            .GetEntityTypes()
            .Single(entity => entity.GetTableName() == "WideAdjacencyCompactNode");

        var originalMap = host
            .Model
            .GetEntityTypes()
            .Single(entity =>
                entity.GetTableName() == "WideAdjacencyCompactOriginal");

        var nodeReferences = await host
            .Set<Dictionary<string, object>>(nodeMap.Name)
            .LongCountAsync(cancellationToken);

        var originalReferences = await host
            .Set<Dictionary<string, object>>(originalMap.Name)
            .LongCountAsync(cancellationToken);

        // Assert
        Assert.Equal(
            new[] { first, third },
            before
                .Select(node => node.Key)
                .Order());

        Assert.Equal(
            third,
            Assert.Single(after)
                .Key);

        Assert.True(report.IsValid);
        Assert.Equal(2L, nodeReferences);
        Assert.Equal(1L, originalReferences);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>
    /// A suspended Host instance deletion retires coverage instead of publishing an empty replacement.
    /// </summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task SaveGraphHostChangesAsync_SuspendedMappedInstanceDeletion_RetiresItsNativeScopeAndGenerations(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = database.CreateContext<MappedContext>(options => new MappedContext(options));
        await host.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var instance = new MappedInstance { Id = 1 };
        host.Add(instance);
        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        var scope = host
            .Model
            .GetEntityTypes()
            .Single(entity => entity.GetTableName() == "MappedAdjacencyScope");

        var generations = host
            .Model
            .GetEntityTypes()
            .Single(entity =>
                entity.GetTableName() == "MappedAdjacencyGeneration");

        var beforeScopes = await host
            .Set<Dictionary<string, object>>(scope.Name)
            .LongCountAsync(cancellationToken);

        var beforeGenerations = await host
            .Set<Dictionary<string, object>>(generations.Name)
            .LongCountAsync(cancellationToken);

        host.Remove(instance);

        // Act
        var saved = await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        var remainingScopes = await host
            .Set<Dictionary<string, object>>(scope.Name)
            .LongCountAsync(cancellationToken);

        var remainingGenerations = await host
            .Set<Dictionary<string, object>>(generations.Name)
            .LongCountAsync(cancellationToken);

        var missing = await Record.ExceptionAsync(() => host
            .Graph<MappedGraph>()
            .InGraph(1L)
            .Nodes
            .ToListAsync(cancellationToken));

        // Assert
        Assert.Equal(1L, beforeScopes);
        Assert.Equal(1L, beforeGenerations);
        Assert.Equal(1, saved);
        Assert.Equal(0L, remainingScopes);
        Assert.Equal(0L, remainingGenerations);
        Assert.Equal(
            GraphReferenceRole.Graph,
            Assert.IsType<GraphReferenceException>(missing)
                .Role);

        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    private static bool UsesOriginalAndArcs(
        string sql
    ) => sql.Contains("ProviderEdges", StringComparison.Ordinal)
        && sql.Contains("ProviderAdjacencyMultiArc", StringComparison.Ordinal);

    private static async Task RemoveArcAsync(
        ProviderContext host,
        long key,
        CancellationToken cancellationToken
    )
    {
        var sql = host.GetService<ISqlGenerationHelper>();
        var table = host
            .Model
            .GetEntityTypes()
            .Single(entity => entity.GetTableName() == "ProviderAdjacencyMultiArc");

        var text = $$"""
            DELETE
            FROM {{
                sql.DelimitIdentifier(table.GetTableName()!, table.GetSchema())
            }}
            WHERE {{sql.DelimitIdentifier("L0")}} = {0}
            """;

        // WHY: This deliberate out-of-contract corruption exercises the explicit maintenance
        // boundary. No Graph writer is allowed to silently manufacture a new coverage proof here.
        _ = await host.Database.ExecuteSqlRawAsync(text, new object[] { key }, cancellationToken);
    }

    private static async Task<long> CountArcsAsync(
        ProviderContext host,
        CancellationToken cancellationToken
    )
    {
        var sql = host.GetService<ISqlGenerationHelper>();
        var table = host
            .Model
            .GetEntityTypes()
            .Single(entity => entity.GetTableName() == "ProviderAdjacencyMultiArc");

        await using var command = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = host.Database.CurrentTransaction!.GetDbTransaction();
        command.CommandText = $$"""
            SELECT COUNT(*)
            FROM {{
                sql.DelimitIdentifier(table.GetTableName()!, table.GetSchema())
            }}
            """;

        var count = await command.ExecuteScalarAsync(cancellationToken);

        return Convert.ToInt64(count, CultureInfo.InvariantCulture);
    }

    private sealed class DirectContext : DbContext
    {
        public DirectContext(
            DbContextOptions<DirectContext> options
        )
            : base(options) { }

        protected override void OnModelCreating(
            ModelBuilder model
        )
        {
            model
                .Entity<DirectNode>()
                .ToTable("ProviderNodes")
                .HasKey(row => row.Id);

            model
                .Entity<DirectNode>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            model
                .Entity<DirectEdge>()
                .ToTable("ProviderEdges")
                .HasKey(row => row.Id);

            model
                .Entity<DirectEdge>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            model.HasGraph<DirectGraph>(graph =>
            {
                graph
                    .HasIdentity("providers.direct-reference")
                    .FixedInstance(1L)
                    .IsDirected()
                    .IsMultigraph()
                    .AllowSelfEdges();

                graph.Nodes<DirectNode>(node => node.HasNodeKey(row => row.Id));
                graph.Edges<DirectEdge>(edge => edge
                    .HasEdgeKey(row => row.Id)
                    .HasSource(row => row.Source)
                    .HasTarget(row => row.Target));
            });
        }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class DirectGraph : GraphAccess<long, long, long> { }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class DirectNode
    {
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class DirectEdge
    {
        public long Id { get; set; }
        public long Source { get; set; }
        public long Target { get; set; }
    }

    private sealed class WideContext : DbContext
    {
        public WideContext(
            DbContextOptions<WideContext> options
        )
            : base(options) { }

        protected override void OnModelCreating(
            ModelBuilder model
        )
        {
            var nodes = model.Entity<WideNode>();
            nodes
                .ToTable("WideNodes")
                .HasKey(row => row.Id);

            nodes
                .Property(row => row.Id)
                .HasConversion<byte[]>()
                .HasMaxLength(16)
                .IsFixedLength()
                .ValueGeneratedNever();

            var edges = model.Entity<WideEdge>();
            edges
                .ToTable("WideEdges")
                .HasKey(row => row.Id);

            edges
                .Property(row => row.Id)
                .HasConversion<byte[]>()
                .HasMaxLength(16)
                .IsFixedLength()
                .ValueGeneratedNever();

            edges
                .Property(row => row.Source)
                .HasConversion<byte[]>()
                .HasMaxLength(16)
                .IsFixedLength();

            edges
                .Property(row => row.Target)
                .HasConversion<byte[]>()
                .HasMaxLength(16)
                .IsFixedLength();

            edges
                .Property(row => row.Kind)
                .HasConversion<byte>();

            model.HasGraph<WideGraph>(graph =>
            {
                graph
                    .HasIdentity("providers.compact-wide")
                    .FixedInstance(1L)
                    .IsMixed()
                    .IsMultigraph();

                graph.Nodes<WideNode>(node => node.HasNodeKey(row => row.Id));
                graph.Edges<WideEdge>(edge => edge
                    .HasEdgeKey(row => row.Id)
                    .HasSource(row => row.Source)
                    .HasTarget(row => row.Target)
                    .HasKind(row => row.Kind));

                graph.Adjacency(storage => storage
                    .ToTables("WideAdjacency")
                    .CompactNodeReferences()
                    .CompactOriginalReferences());
            });
        }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class WideGraph : GraphAccess<long, Guid, Guid> { }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class WideNode
    {
        public Guid Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class WideEdge
    {
        public Guid Id { get; set; }
        public Guid Source { get; set; }
        public Guid Target { get; set; }
        public EdgeKind Kind { get; set; }
    }

    private sealed class MappedContext : DbContext
    {
        public MappedContext(
            DbContextOptions<MappedContext> options
        )
            : base(options) { }

        protected override void OnModelCreating(
            ModelBuilder model
        )
        {
            model
                .Entity<MappedInstance>()
                .ToTable("MappedInstances")
                .HasKey(row => row.Id);

            model
                .Entity<MappedInstance>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            model
                .Entity<MappedNode>()
                .ToTable("MappedNodes")
                .HasKey(row => new
                {
                    row.GraphId,
                    row.Id,
                });

            model
                .Entity<MappedNode>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            model.HasGraph<MappedGraph>(graph =>
            {
                graph
                    .HasIdentity("providers.mapped-retirement")
                    .IsDirected();

                graph.Instances<MappedInstance>(instance => instance.HasGraphKey(row => row.Id));
                graph.Nodes<MappedNode>(node => node
                    .HasGraphKey(row => row.GraphId)
                    .HasNodeKey(row => row.Id));

                graph.Adjacency(storage => storage
                    .ToTables("MappedAdjacency")
                    .CompactNodeReferences());
            });
        }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class MappedGraph : GraphAccess<long, long> { }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class MappedInstance
    {
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class MappedNode
    {
        public long GraphId { get; set; }
        public long Id { get; set; }
    }

    private sealed class Reads : DbCommandInterceptor
    {
        internal ConcurrentQueue<string> Commands { get; } = new();

        public override ValueTask<InterceptionResult<DbDataReader>>
            ReaderExecutingAsync(
                DbCommand command,
                CommandEventData eventData,
                InterceptionResult<DbDataReader> result,
                CancellationToken cancellationToken
            )
        {
            Commands.Enqueue(command.CommandText);

            return ValueTask.FromResult(result);
        }
    }
}
