namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Verifies actual Host node births and dependent originals within the same admitted save.</summary>
public sealed class GraphHostNodeBirthTests
{
    private readonly GraphDatabaseFixture _fixture;

    public GraphHostNodeBirthTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Rejects an unregistered lifecycle registry before it can retain proofs outside operation
    /// cleanup.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ObserveSourceBaselineAsync_UnregisteredLifecycleEvidence_CannotCaptureOrRetainASourceBaseline(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureKnown,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await host.Database.ExecuteSqlRawAsync("INSERT INTO `NativeGraphs` (`Id`) VALUES (7)", cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        await host
            .Graph<KnownBirthGraph>()
            .InGraph(7L)
            .RebuildAsync(cancellationToken);

        var binding = GraphBinding.Create(host, typeof(KnownBirthGraph));
        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        var boundary = new MySqlGraphMutationBoundary();
        await using var frame =
            await MySqlGraphMutationScope.OpenAsync(binding, execution, boundary, cancellationToken);

        using var maintenance = await MySqlGraphWriteProtection.InspectAsync(frame, binding, 7L, cancellationToken);
        var protection = maintenance.Protection;
        var source = binding.Descriptor.Sources.First(candidate =>
            candidate.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode);

        var unregistered = new MySqlGraphWriteProtection.LifecycleEvidence(protection);
        var retained = execution.RetainedRecords;
        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(() =>
            unregistered
                .ObserveSourceBaselineAsync(source, cancellationToken)
                .AsTask());

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.Equal(retained, execution.RetainedRecords);
        Assert.Empty(database.Probe.Commands);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Allocates certified known-key births before maintaining their same-save incident originals.</summary>
    [Theory]
    [MemberData(nameof(GraphMutationRollbackTests.OriginalEffects), MemberType = typeof(GraphMutationRollbackTests))]
    public async Task ExecuteAsync_KnownNodeAndIncidentEdge_ShareOneHostSaveAndRollback(
        string target,
        bool fail
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureKnown,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await host.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO `NativeGraphs` (`Id`)
            VALUES (7);INSERT INTO `NativeNodes` (`StorageId`,`GraphId`,`Id`,`TenantId`,`Enabled`)
            VALUES (101,7,1,0,1),(102,7,2,0,1),(103,7,3,0,1)
            """,
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var graph = host
            .Graph<KnownBirthGraph>()
            .InGraph(7L)
            .Structural();

        await graph.RebuildAsync(cancellationToken);
        await graph.RebuildAsync(cancellationToken);
        var original = new InvalidOperationException("Injected failure after actual same-save node and edge birth.");
        var node = new NativeNode
        {
            GraphId = 7L,
            Id = 4L,
            Enabled = true,
        };

        var edge = new NativeEdge
        {
            GraphId = 7L,
            FromId = 1L,
            ToId = 4L,
            Enabled = true,
        };

        List<GraphDirectEdgeChange<long, long, SimpleEdgeKey<long>>>? changes = null;
        var saved = 0;

        // Act
        var failure = await Record.ExceptionAsync(() => graph
            .Mutations()
            .WithDirectChanges()
            .ExecuteAsync(
                async (writer, callbackCancellationToken) => await writer
                    .Node(4L)
                    .AddUsingHostAsync(
                        async saveCancellationToken =>
                        {
                            // WHY: The awaited mutation or Host-save operation finishes its callback before this
                            // context is disposed.
                            // ReSharper disable once AccessToDisposedClosure
                            host.AddRange(node, edge);

                            // WHY: The awaited mutation or Host-save operation finishes its callback before this
                            // context is disposed.
                            // ReSharper disable once AccessToDisposedClosure
                            saved = await host.SaveGraphHostChangesAsync(

                                // ReSharper disable once AccessToDisposedClosure
                                host.SaveChangesAsync,
                                saveCancellationToken);

                            if (fail)
                            {
                                throw original;
                            }
                        },
                        callbackCancellationToken),
                async (effects, callbackCancellationToken) =>
                    changes = await effects.DirectEdges!.ToListAsync(callbackCancellationToken),
                cancellationToken));

        var nodes = await host
            .Set<NativeNode>()
            .CountAsync(cancellationToken);

        var edges = await host
            .Set<NativeEdge>()
            .CountAsync(cancellationToken);

        var maps = await MaintenanceFixture.ScalarAsync(
            host,
            "SELECT COUNT(*) FROM `HostBirth_CompactNode` WHERE `N0`=4",
            cancellationToken);

        // Assert
        Assert.Equal(2, saved);
        Assert.True(node.StorageId > 0);
        Assert.True(edge.StorageId > 0);
        Assert.Equal(
            fail
                ? 3
                : 4,
            nodes);

        Assert.Equal(
            fail
                ? 0
                : 1,
            edges);

        Assert.Equal(
            fail
                ? 0
                : 2,
            maps);

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, host.Database.CurrentTransaction);

        if (fail)
        {
            Assert.Same(original, failure);
            Assert.Null(changes);
            Assert.Equal(
                GraphRollbackDisposition.ScopeRolledBackHostUsable,
                GraphFailures.Inspect(original)!.Disposition);
        }
        else
        {
            Assert.Null(failure);
            Assert.NotNull(changes);
            var changed = Assert.Single(changes);
            Assert.Equal(GraphDirectEdgeChangeKind.Added, changed.Kind);
            Assert.Equal(1L, changed.Edge.Source);
            Assert.Equal(4L, changed.Edge.Target);
        }
    }

    /// <summary>Uses generated canonical output and dependent FK propagation before compact allocation.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ExecuteAsync_GeneratedCanonicalNodeAndDependentEdge_UseRealSavedOutputs(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureGenerated,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await host.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO `NativeGraphs` (`Id`)
            VALUES (7);INSERT INTO `GeneratedHostNodes` (`Id`,`Slot`,`GraphId`,`Name`)
            VALUES (1,0,7,'one')
            """,
            cancellationToken);

        var source = await host
            .Set<GeneratedHostNode>()
            .SingleAsync(row => row.Id == 1L, cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var graph = host
            .Graph<GeneratedBirthGraph>()
            .InGraph(7L)
            .Structural();

        var definition = GraphModelMapping.Get(host.Model, typeof(GeneratedBirthGraph));
        Assert.Contains(definition.Adjacency!.Tables, table => table.Role is GraphAdjacencyTableRole.CompactNode);
        await graph.RebuildAsync(cancellationToken);
        var node = new GeneratedHostNode
        {
            GraphId = 7L,
            Name = "two",
        };

        var edge = new GeneratedHostEdge
        {
            GraphId = 7L,
            Source = source,
            Target = node,
        };

        List<GraphDirectEdgeChange<long, long, SimpleEdgeKey<long>>>? changes = null;
        var saved = 0;

        // Act
        var receipt = await graph
            .Mutations()
            .WithDirectChanges()
            .ExecuteAsync(
                async (_, callbackCancellationToken) =>
                {
                    host.AddRange(node, edge);
                    saved = await host.SaveGraphHostChangesAsync(
                        host.SaveChangesAsync,
                        callbackCancellationToken);
                },
                async (effects, callbackCancellationToken) =>
                    changes = await effects.DirectEdges!.ToListAsync(callbackCancellationToken),
                cancellationToken);

        var map = await host
            .Database
            .SqlQuery<long>(
                $"SELECT COUNT(*) AS `Value` FROM `GeneratedBirth_CompactNode` WHERE `N0`={node.Id}")
            .SingleAsync(cancellationToken);

        var reachable = await graph.CanReachAsync(1L, node.Id, cancellationToken);

        // Assert
        Assert.Equal(2, saved);
        Assert.True(node.StorageId > 0L);
        Assert.True(node.Id > 1L);
        Assert.True(edge.Id > 0L);
        Assert.Equal(node.Id, edge.ToId);
        Assert.Equal(1L, edge.FromId);
        Assert.Equal(1L, map);
        Assert.True(reachable);
        Assert.True(receipt.HasDirectChanges);
        Assert.Equal(1L, receipt.CompletedOperationCount);
        Assert.NotNull(changes);
        var changed = Assert.Single(changes);
        Assert.Equal(GraphDirectEdgeChangeKind.Added, changed.Kind);
        Assert.Equal(1L, changed.Edge.Source);
        Assert.Equal(node.Id, changed.Edge.Target);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    private static void ConfigureKnown(
        ModelBuilder model
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        model.HasGraph<KnownBirthGraph>(graph =>
        {
            graph
                .HasIdentity("host.birth.known")
                .IsDirected();

            graph.Instances<NativeGraphInstance>(instance => instance.HasGraphKey(row => row.Id));
            graph.HostNodes<NativeNode>(node => node
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id)
                .WhereSource(row => row.Enabled));

            graph.Edges<NativeEdge>(edge => edge
                .HasGraphKey(row => row.GraphId)
                .HasSource(row => row.FromId)
                .HasTarget(row => row.ToId));

            graph.Adjacency(storage => storage
                .ToTables("HostBirth_")
                .CompactNodeReferences()
                .CompactOriginalReferences());
        });
    }

    private static void ConfigureGenerated(
        ModelBuilder model
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        model
            .Entity<GeneratedHostNode>()
            .ToTable("GeneratedHostNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.StorageId,
                row.Slot,
            });

        model
            .Entity<GeneratedHostNode>()
            .Property(row => row.StorageId)
            .ValueGeneratedOnAdd();

        model
            .Entity<GeneratedHostNode>()
            .Property(row => row.Slot)
            .ValueGeneratedNever();

        model
            .Entity<GeneratedHostNode>()
            .Property(row => row.Id)
            .HasDefaultValueSql("UUID_SHORT()")
            .ValueGeneratedOnAdd();

        model
            .Entity<GeneratedHostNode>()
            .Property(row => row.Name)
            .HasMaxLength(40);

        model
            .Entity<GeneratedHostEdge>()
            .ToTable("GeneratedHostEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<GeneratedHostEdge>()
            .Property(row => row.Id)
            .ValueGeneratedOnAdd();

        model
            .Entity<GeneratedHostEdge>()
            .HasOne(row => row.Source)
            .WithMany()
            .HasForeignKey(row => row.FromId)
            .HasPrincipalKey(row => row.Id)
            .OnDelete(DeleteBehavior.Restrict);

        model
            .Entity<GeneratedHostEdge>()
            .HasOne(row => row.Target)
            .WithMany()
            .HasForeignKey(row => row.ToId)
            .HasPrincipalKey(row => row.Id)
            .OnDelete(DeleteBehavior.Restrict);

        model.HasGraph<GeneratedBirthGraph>(graph =>
        {
            graph
                .HasIdentity("host.birth.generated")
                .IsDirected();

            graph.Instances<NativeGraphInstance>(instance => instance.HasGraphKey(row => row.Id));
            graph.HostNodes<GeneratedHostNode>(node => node
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id)
                .WhereSource(row => row.Name != "excluded"));

            graph.Edges<GeneratedHostEdge>(edge => edge
                .HasGraphKey(row => row.GraphId)
                .HasSource(row => row.FromId)
                .HasTarget(row => row.ToId));

            graph.Adjacency(storage => storage
                .ToTables("GeneratedBirth_")
                .CompactNodeReferences()
                .CompactOriginalReferences());
        });
    }

    /// <summary>Declares known logical Host keys with generated physical locators.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class KnownBirthGraph : GraphAccess<long, long> { }

    /// <summary>Declares generated logical Host keys and genuine dependent output propagation.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class GeneratedBirthGraph : GraphAccess<long, long> { }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class GeneratedHostNode : INativeHostEntity
    {
        public GeneratedHostNode()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        public long StorageId { get; set; }
        public long Slot { get; set; }
        public long Id { get; set; }
        public long GraphId { get; set; }
        public string Name { get; set; } = string.Empty;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class GeneratedHostEdge : INativeHostEntity
    {
        public GeneratedHostEdge()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        public long Id { get; set; }
        public long GraphId { get; set; }
        public long FromId { get; set; }
        public long ToId { get; set; }
        public GeneratedHostNode Source { get; set; } = null!;
        public GeneratedHostNode Target { get; set; } = null!;
    }
}
