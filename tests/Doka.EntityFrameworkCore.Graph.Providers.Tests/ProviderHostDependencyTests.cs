namespace Doka.Graph.Providers.Tests;

/// <summary>Verifies old membership and keys when only declared Host dependencies are tracked.</summary>
public sealed class ProviderHostDependencyTests
{
    private readonly ProviderDatabaseFixture _fixture;

    public ProviderHostDependencyTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>A principal-key change invalidates the unchanged original's token and updates its endpoint.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ExecuteAsync_DeclaredPrincipal_ChangeUpdatesAnUntrackedOriginalAndRejectsItsOldToken(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = database.CreateContext<DependencyContext>(options => new DependencyContext(options));
        await InitializeAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var scope = host
            .Graph<DependencyGraph>()
            .InGraph(1L)
            .Structural();

        var writer = scope.Mutations();
        var before = await writer
            .Edge(11)
            .ReadVersionAsync(cancellationToken);

        var principal = await host.Principals.SingleAsync(row => row.StorageId == 2, cancellationToken);
        var mutablePayloadIsKey = host.Model.FindEntityType(typeof(DependencyPrincipal))!
            .FindProperty(nameof(DependencyPrincipal.CanonicalId))!.IsKey();

        principal.CanonicalId = 222;
        var saved = 0;
        List<EndpointChange> changes = [];

        // Act
        var receipt = await writer
            .WithDirectChanges()
            .ExecuteAsync(
                async (_, currentCancellationToken) =>
                {
                    saved = await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, currentCancellationToken);
                },
                async (effects, currentCancellationToken) =>
                {
                    changes = await effects.DirectEdges!
                        .Select(change => new EndpointChange(
                            change.Kind,
                            change.Edge.Source,
                            change.Edge.Target))
                        .ToListAsync(currentCancellationToken);
                },
                cancellationToken);

        var trackedOriginals = host
            .ChangeTracker
            .Entries<DependencyEdge>()
            .Count();

        host.ChangeTracker.Clear();
        var reached = await scope
            .OutgoingNeighborsOf(101L)
            .Select(node => node.Key)
            .ToListAsync(cancellationToken);

        var after = await writer
            .Edge(11)
            .ReadVersionAsync(cancellationToken);

        var stale = await Record.ExceptionAsync(() => writer
            .Edge(11)
            .IfVersion(before)
            .WithData(DependencyGraph.EdgeData)
            .ReplaceAsync(new LabelValue("stale"), cancellationToken));

        var stored = await host
            .Edges
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        var report = await scope
            .Maintenance()
            .ValidateAsync(cancellationToken);

        // Assert
        Assert.Equal(1, saved);
        Assert.False(mutablePayloadIsKey);
        Assert.Equal(1L, receipt.CompletedOperationCount);
        Assert.Equal(2, changes.Count);
        Assert.Contains(new EndpointChange(GraphDirectEdgeChangeKind.Removed, 101, 202), changes);
        Assert.Contains(new EndpointChange(GraphDirectEdgeChangeKind.Added, 101, 222), changes);
        Assert.Equal(0, trackedOriginals);
        Assert.Equal(222L, Assert.Single(reached));
        Assert.NotEqual(before.Export(), after.Export());
        Assert.Equal(
            GraphMutationRejectionReason.VersionConflict,
            Assert.IsType<GraphMutationRejectedException>(stale)
                .Reason);

        Assert.Equal(11L, stored.Id);
        Assert.Equal(1L, stored.FromStorageId);
        Assert.Equal(2L, stored.ToStorageId);
        Assert.Equal("original", stored.Label);
        Assert.True(report.IsValid);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>Leaving and reentering a source creates a fresh lifetime while preserving its Host row.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task SaveGraphHostChangesAsync_Declared_FilterDependencyRetiresAndRecreatesAnUntrackedNodeLifetime(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = database.CreateContext<DependencyContext>(options => new DependencyContext(options));
        await InitializeAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var scope = host
            .Graph<DependencyGraph>()
            .InGraph(1L)
            .Structural();

        var writer = scope.Mutations();
        var before = await writer
            .Node(303)
            .ReadVersionAsync(cancellationToken);

        var rule = await host.Rules.SingleAsync(row => row.Id == 33, cancellationToken);

        // Act
        rule.Enabled = false;
        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        var absent = !await scope.ContainsNodeAsync(303L, cancellationToken);
        var retainedPhysical = await host
            .Nodes
            .AsNoTracking()
            .CountAsync(row => row.StorageId == 3, cancellationToken);

        var withdrawn = await scope
            .Maintenance()
            .ValidateAsync(cancellationToken);

        rule.Enabled = true;
        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        var trackedNodes = host
            .ChangeTracker
            .Entries<DependencyNode>()
            .Count();

        host.ChangeTracker.Clear();
        var present = await scope.ContainsNodeAsync(303L, cancellationToken);
        var after = await writer
            .Node(303)
            .ReadVersionAsync(cancellationToken);

        var stale = await Record.ExceptionAsync(() => writer
            .Node(303)
            .IfVersion(before)
            .WithData(DependencyGraph.NodeData)
            .ReplaceAsync(new LabelValue("stale"), cancellationToken));

        var report = await scope
            .Maintenance()
            .ValidateAsync(cancellationToken);

        // Assert
        Assert.True(absent);
        Assert.Equal(1, retainedPhysical);
        Assert.True(withdrawn.IsValid);
        Assert.Equal(0, trackedNodes);
        Assert.True(present);
        Assert.NotEqual(before.Export(), after.Export());
        Assert.Equal(
            GraphMutationRejectionReason.VersionConflict,
            Assert.IsType<GraphMutationRejectedException>(stale)
                .Reason);

        Assert.True(report.IsValid);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    private static async Task InitializeAsync(
        DependencyContext host,
        CancellationToken cancellationToken
    )
    {
        await host.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(ProviderTarget.MutationIsolation, cancellationToken);

        var maintenance = host
            .Graph<DependencyGraph>()
            .InGraph(1L)
            .Structural()
            .Maintenance();

        // WHY: This is preexisting Host data. Initialize the physical rows before establishing
        // Graph's baseline; tracking both table-sharing aliases would test a different write plan.
        await InsertAsync(
            host,
            new DependencyPrincipal
            {
                StorageId = 1,
                CanonicalId = 101,
            },
            cancellationToken);

        await InsertAsync(
            host,
            new DependencyPrincipal
            {
                StorageId = 2,
                CanonicalId = 202,
            },
            cancellationToken);

        await InsertAsync(
            host,
            new DependencyPrincipal
            {
                StorageId = 3,
                CanonicalId = 303,
            },
            cancellationToken);

        await InsertAsync(
            host,
            new DependencyRule
            {
                Id = 11,
                NodeStorageId = 1,
            },
            cancellationToken);

        await InsertAsync(
            host,
            new DependencyRule
            {
                Id = 22,
                NodeStorageId = 2,
            },
            cancellationToken);

        await InsertAsync(
            host,
            new DependencyRule
            {
                Id = 33,
                NodeStorageId = 3,
            },
            cancellationToken);

        await InsertAsync(
            host,
            new DependencyEdge
            {
                Id = 11,
                FromStorageId = 1,
                ToStorageId = 2,
            },
            cancellationToken);

        await maintenance.RebuildAsync(cancellationToken);
        await maintenance.InitializePrivateProofsAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        host.ChangeTracker.Clear();
    }

    private static async Task InsertAsync<TEntity>(
        DependencyContext host,
        TEntity row,
        CancellationToken cancellationToken
    )
        where TEntity : class
    {
        var metadata = host.Model.FindEntityType(typeof(TEntity))!;
        var table = StoreObjectIdentifier.Table(metadata.GetTableName()!, metadata.GetSchema());
        var sql = host.GetService<ISqlGenerationHelper>();
        var properties = metadata
            .GetProperties()
            .ToArray();

        var columns = properties.Select(property => sql.DelimitIdentifier(property.GetColumnName(table)!));
        var parameters = new string[properties.Length];
        await using var command = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = host.Database.CurrentTransaction!.GetDbTransaction();

        for (var index = 0; index < properties.Length; index++)
        {
            var property = properties[index];
            var name = "value" + index.ToString(CultureInfo.InvariantCulture);
            parameters[index] = sql.GenerateParameterName(name);
            command.Parameters.Add(
                property
                    .GetRelationalTypeMapping()
                    .CreateParameter(
                        command,
                        name,
                        property
                            .GetGetter()
                            .GetClrValue(row),
                        property.IsNullable));
        }

        command.CommandText = $$"""
            INSERT INTO {{sql.DelimitIdentifier(table.Name, table.Schema)}} ({{string.Join(", ", columns)}})
            VALUES ({{string.Join(", ", parameters)}})
            """;

        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private sealed class DependencyContext : DbContext
    {
        public DependencyContext(
            DbContextOptions<DependencyContext> options
        )
            : base(options) { }

        internal DbSet<DependencyNode> Nodes => Set<DependencyNode>();
        internal DbSet<DependencyPrincipal> Principals => Set<DependencyPrincipal>();
        internal DbSet<DependencyRule> Rules => Set<DependencyRule>();
        internal DbSet<DependencyEdge> Edges => Set<DependencyEdge>();

        protected override void OnModelCreating(
            ModelBuilder model
        )
        {
            var nodes = model.Entity<DependencyNode>();
            nodes
                .ToTable("DependencyNodes")
                .HasKey(row => row.StorageId);

            nodes
                .Property(row => row.StorageId)
                .HasColumnName("StorageId")
                .ValueGeneratedNever();

            nodes
                .Property(row => row.ScopeId)
                .HasColumnName("ScopeId");

            nodes
                .Property(row => row.CanonicalId)
                .HasColumnName("CanonicalId")
                .ValueGeneratedNever();

            nodes
                .Property(row => row.Label)
                .HasColumnName("Label")
                .HasMaxLength(80);

            var principals = model.Entity<DependencyPrincipal>();
            principals
                .ToTable("DependencyNodes")
                .HasKey(row => row.StorageId);

            principals
                .Property(row => row.StorageId)
                .HasColumnName("StorageId")
                .ValueGeneratedNever();

            principals
                .Property(row => row.ScopeId)
                .HasColumnName("ScopeId");

            principals
                .Property(row => row.CanonicalId)
                .HasColumnName("CanonicalId")
                .ValueGeneratedNever();

            principals
                .Property(row => row.Label)
                .HasColumnName("Label")
                .HasMaxLength(80);

            // WHY: Adjacency's graph read witness legitimately uses a composite EF principal key.
            // The existing Host writer maps the same column as mutable payload, rather than
            // attempting to mutate an EF key on the read alias. No graph FK is weakened.
            nodes
                .HasOne(row => row.Principal)
                .WithOne(row => row.Graph)
                .HasForeignKey<DependencyNode>(row => row.StorageId)
                .IsRequired();

            principals
                .Navigation(row => row.Graph)
                .IsRequired();

            var rules = model.Entity<DependencyRule>();
            rules
                .ToTable("DependencyRules")
                .HasKey(row => row.Id);

            rules
                .Property(row => row.Id)
                .ValueGeneratedNever();

            rules
                .HasOne<DependencyNode>()
                .WithMany(row => row.Rules)
                .HasForeignKey(row => row.NodeStorageId)
                .OnDelete(DeleteBehavior.Restrict);

            var edges = model.Entity<DependencyEdge>();
            edges
                .ToTable("DependencyEdges")
                .HasKey(row => row.Id);

            edges
                .Property(row => row.Id)
                .ValueGeneratedNever();

            edges
                .Property(row => row.Label)
                .HasMaxLength(80);

            edges
                .HasOne(row => row.From)
                .WithMany()
                .HasForeignKey(row => row.FromStorageId)
                .OnDelete(DeleteBehavior.Restrict);

            edges
                .HasOne(row => row.To)
                .WithMany()
                .HasForeignKey(row => row.ToStorageId)
                .OnDelete(DeleteBehavior.Restrict);

            model.HasGraph<DependencyGraph>(graph =>
            {
                graph
                    .HasIdentity("providers.nonlocal-host")
                    .FixedInstance(1L)
                    .IsDirected()
                    .IsMultigraph();

                graph.PrivateInstanceProofs(proof => proof
                    .Version()
                    .Incarnation()
                    .ToTable("DependencyGraphProofs"));

                graph.Nodes<DependencyNode>(node => node
                    .HasNodeKey(row => row.CanonicalId)
                    .WhereSource(row => row.ScopeId == 1 && row.Rules.Any(rule => rule.Enabled))
                    .HasData(DependencyGraph.NodeData, data => data.Map(value => value.Value, row => row.Label))
                    .PrivateProofs(proof => proof
                        .Version()
                        .Incarnation()
                        .ToTable("DependencyNodeProofs")));

                graph.Edges<DependencyEdge>(edge => edge
                    .HasEdgeKey(row => row.Id)
                    .HasSourceReference(row => row.From)
                    .HasTargetReference(row => row.To)
                    .HasData(DependencyGraph.EdgeData, data => data.Map(value => value.Value, row => row.Label))
                    .PrivateProofs(proof => proof
                        .Version()
                        .Incarnation()
                        .ToTable("DependencyEdgeProofs")));

                graph.HasHostReadProof<long>(
                    "nonlocal-host",
                    proof => proof
                        .FromPrivateInstance()
                        .Nodes<DependencyNode>()
                        .Edges<DependencyEdge>()
                        .FixedDependency<DependencyPrincipal>()
                        .FixedDependency<DependencyRule>());

                graph.Adjacency(storage => storage.ToTables("DependencyAdjacency"));
            });
        }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class DependencyGraph : GraphAccess<long, long, long>
    {
        internal static GraphData<LabelValue> NodeData { get; } = new("dependency.node-label");
        internal static GraphData<LabelValue> EdgeData { get; } = new("dependency.edge-label");
    }

    private sealed record LabelValue(string Value);

    // WHY: The test compares this record by its value equality; its values are not read one by one.
    private sealed record EndpointChange(

        // ReSharper disable once NotAccessedPositionalProperty.Local
        GraphDirectEdgeChangeKind Kind,

        // ReSharper disable once NotAccessedPositionalProperty.Local
        long Source,

        // ReSharper disable once NotAccessedPositionalProperty.Local
        long Target
    );

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class DependencyNode
    {
        public long StorageId { get; set; }
        public long ScopeId { get; set; } = 1;
        public long CanonicalId { get; set; }
        public string Label { get; set; } = "node";
        public ICollection<DependencyRule> Rules { get; } = new List<DependencyRule>();
        public DependencyPrincipal Principal { get; set; } = null!;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class DependencyPrincipal
    {
        public long StorageId { get; set; }
        public long ScopeId { get; set; } = 1;
        public long CanonicalId { get; set; }
        public string Label { get; set; } = "node";
        public DependencyNode Graph { get; set; } = null!;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class DependencyRule
    {
        public long Id { get; set; }
        public long ScopeId { get; set; } = 1;
        public long NodeStorageId { get; set; }
        public bool Enabled { get; set; } = true;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class DependencyEdge
    {
        public long Id { get; set; }
        public long FromStorageId { get; set; }
        public long ToStorageId { get; set; }
        public string Label { get; set; } = "original";
        public DependencyNode From { get; set; } = null!;
        public DependencyNode To { get; set; } = null!;
    }
}
