namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Verifies public token identity through converted composite and binary mapped keys.</summary>
public sealed class GraphVersionIdentityTests
{
    private readonly GraphDatabaseFixture _fixture;

    public GraphVersionIdentityTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>
    /// Imports pure typed values from actual token coordinates and rejects another initialized instance.
    /// </summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ImportNodeVersion_ConvertedCompositeBinaryIdentity_IsOwnedAndRetainsOriginalInstance(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        // WHY: These are binary test values spelled as bytes, not text.
        // ReSharper disable once UseUtf8StringLiteral
        byte[] bytes = [0, 39, 92];
        var originalGraph = new CompositeGraphKey(17L, new ScopeCode("SCOPE"));
        var otherGraph = new CompositeGraphKey(99L, new ScopeCode("other"));
        var key = new CompositeNodeKey(3, "PERSON", new BinaryId(bytes));
        byte[] exported;
        await using (var first = database.CreateContext())
        {
            await first.Database.ExecuteSqlRawAsync(
                "INSERT INTO `IdentityInstances` (`Tenant`, `Scope`) VALUES (17, 'scope'), (99, 'other')",
                cancellationToken);

            await first.Database.ExecuteSqlRawAsync(
                """
                INSERT INTO `IdentityNodes` (`Tenant`, `Scope`, `Kind`, `Family`, `Id`)
                VALUES (17, 'scope', 3, 'PeRsOn', {0}), (99, 'other', 3, 'PeRsOn', {0})
                """,
                [bytes],
                cancellationToken);

            await using var transaction = await first.Database.BeginTransactionAsync(
                IsolationLevel.RepeatableRead,
                cancellationToken);

            await first
                .Graph<CompositeGraph>()
                .InGraph(originalGraph)
                .Maintenance()
                .InitializePrivateProofsAsync(cancellationToken);

            await first
                .Graph<CompositeGraph>()
                .InGraph(otherGraph)
                .Maintenance()
                .InitializePrivateProofsAsync(cancellationToken);

            exported = (await first
                .Graph<CompositeGraph>()
                .InGraph(originalGraph)
                .Mutations()
                .Node(key)
                .ReadVersionAsync(cancellationToken)).Export();

            await transaction.CommitAsync(cancellationToken);
        }

        await using var host = database.CreateContext();
        var otherWriter = host
            .Graph<CompositeGraph>()
            .InGraph(otherGraph)
            .Mutations();

        using var observation = database.Probe.Observe();

        // Act
        var imported = otherWriter.ImportNodeVersion(exported);
        var commandsDuringImport = database.Probe.Commands.Count;
        var exportedAgain = imported.Export();
        Array.Clear(exported);
        imported.NodeKey.Id.Value[0] = 99;
        await using var outer = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var crossInstance = await Record.ExceptionAsync(() => otherWriter
            .Node(key)
            .IfVersion(imported)
            .EnsureAsync(cancellationToken));

        var originalWriter = host
            .Graph<CompositeGraph>()
            .InGraph(originalGraph)
            .Mutations();

        var noop = await originalWriter
            .Node(key)
            .IfVersion(imported)
            .EnsureAsync(cancellationToken);

        // Assert
        Assert.Equal(0, commandsDuringImport);
        Assert.Equal(originalGraph, imported.Graph.Key);
        Assert.Equal((byte)3, imported.NodeKey.Kind);
        Assert.Equal("person", imported.NodeKey.Family);
        Assert.Equal(
            3L,
            imported
                .State
                .LogicalIdentity[0]
                .Values[0].Value);

        Assert.Equal(
            "PeRsOn",
            imported
                .State
                .LogicalIdentity[0]
                .Values[1].Value);

        Assert.Equal(exportedAgain, imported.Export());
        Assert.Equal(
            GraphMutationRejectionReason.VersionConflict,
            Assert.IsType<GraphMutationRejectedException>(crossInstance)
                .Reason);

        Assert.Equal(GraphAddOutcome.AlreadyPresent, noop.Outcome);

        // WHY: These are binary test values spelled as bytes, not text.
        // ReSharper disable once UseUtf8StringLiteral
        Assert.Equal(new byte[] { 0, 39, 92 }, bytes);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Same(outer, host.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    private static void Configure(
        ModelBuilder model
    )
    {
        model
            .HasCharSet("utf8mb4")
            .UseCollation("utf8mb4_unicode_ci");

        var scope = new ValueConverter<ScopeCode, string>(value => value.Value, value => new ScopeCode(value));
        var binary = new ValueConverter<BinaryId, byte[]>(value => value.Value, value => new BinaryId(value));
        var family = new ValueConverter<string, string>(value => value, value => value.ToLowerInvariant());
        ConfigureInstances(model, scope);
        ConfigureNodes(model, scope, binary, family);
        ConfigureEdges(model, scope, binary, family);
        model.HasGraph<CompositeGraph>(ConfigureGraph);
    }

    private static void ConfigureInstances(
        ModelBuilder model,
        ValueConverter<ScopeCode, string> scope
    )
    {
        model
            .Entity<CompositeInstance>()
            .ToTable("IdentityInstances")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.Tenant,
                row.Scope,
            });

        model
            .Entity<CompositeInstance>()
            .Property(row => row.Tenant)
            .ValueGeneratedNever();

        model
            .Entity<CompositeInstance>()
            .Property(row => row.Scope)
            .HasConversion(scope)
            .HasMaxLength(64);
    }

    private static void ConfigureNodes(
        ModelBuilder model,
        ValueConverter<ScopeCode, string> scope,
        ValueConverter<BinaryId, byte[]> binary,
        ValueConverter<string, string> family
    )
    {
        model
            .Entity<CompositeNode>()
            .ToTable("IdentityNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.Tenant,
                row.Scope,
                row.Kind,
                row.Family,
                row.Id,
            });

        model
            .Entity<CompositeNode>()
            .Property(row => row.Scope)
            .HasConversion(scope)
            .HasMaxLength(64);

        model
            .Entity<CompositeNode>()
            .Property(row => row.Family)
            .HasConversion(family)
            .HasMaxLength(64);

        model
            .Entity<CompositeNode>()
            .Property(row => row.Id)
            .HasConversion(binary)
            .HasColumnType("varbinary(16)");
    }

    private static void ConfigureEdges(
        ModelBuilder model,
        ValueConverter<ScopeCode, string> scope,
        ValueConverter<BinaryId, byte[]> binary,
        ValueConverter<string, string> family
    )
    {
        model
            .Entity<CompositeEdge>()
            .ToTable("IdentityEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<CompositeEdge>()
            .Property(row => row.Id)
            .ValueGeneratedOnAdd();

        model
            .Entity<CompositeEdge>()
            .Property(row => row.Scope)
            .HasConversion(scope)
            .HasMaxLength(64);

        model
            .Entity<CompositeEdge>()
            .Property(row => row.FromFamily)
            .HasConversion(family)
            .HasMaxLength(64);

        model
            .Entity<CompositeEdge>()
            .Property(row => row.ToFamily)
            .HasConversion(family)
            .HasMaxLength(64);

        model
            .Entity<CompositeEdge>()
            .Property(row => row.FromId)
            .HasConversion(binary)
            .HasColumnType("varbinary(16)");

        model
            .Entity<CompositeEdge>()
            .Property(row => row.ToId)
            .HasConversion(binary)
            .HasColumnType("varbinary(16)");
    }

    private static void ConfigureGraph(
        GraphModelBuilder<CompositeGraph> graph
    )
    {
        var graphKey = GraphKey.Components(
            (CompositeGraphKey value) => new
            {
                value.Tenant,
                value.Scope,
            },
            value => new CompositeGraphKey(value.Tenant, value.Scope));

        var nodeKey = GraphKey.Components(
            (CompositeNodeKey value) => new
            {
                value.Kind,
                value.Family,
                value.Id,
            },
            value => new CompositeNodeKey(value.Kind, value.Family, value.Id));

        graph
            .IsDirected()
            .PrivateInstanceProofs(proof => proof
                .Version()
                .Incarnation()
                .ToTable("IdentityInstanceProofs"));

        graph.Instances<CompositeInstance>(instance => instance.HasGraphKey(
            graphKey,
            row => new
            {
                row.Tenant,
                row.Scope,
            }));

        graph.HostNodes<CompositeNode>(node => node
            .HasGraphKey(
                graphKey,
                row => new
                {
                    row.Tenant,
                    row.Scope,
                })
            .HasNodeKey(
                nodeKey,
                row => new
                {
                    row.Kind,
                    row.Family,
                    row.Id,
                })
            .PrivateProofs(proof => proof
                .Version()
                .Incarnation()
                .ToTable("IdentityNodeProofs")));

        graph.Edges<CompositeEdge>(edge => edge
            .HasGraphKey(
                graphKey,
                row => new
                {
                    row.Tenant,
                    row.Scope,
                })
            .HasSource(
                nodeKey,
                row => new
                {
                    Kind = row.FromKind,
                    Family = row.FromFamily,
                    Id = row.FromId,
                })
            .HasTarget(
                nodeKey,
                row => new
                {
                    Kind = row.ToKind,
                    Family = row.ToFamily,
                    Id = row.ToId,
                })
            .PrivateProofs(proof => proof
                .Version()
                .Incarnation()
                .ToTable("IdentityEdgeProofs")));
    }

    /// <summary>Uses converted composite graph and node identities.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CompositeGraph : GraphAccess<CompositeGraphKey, CompositeNodeKey>;

    /// <summary>Retains an explicitly mapped scalar value object.</summary>
    public readonly record struct ScopeCode(string Value);

    /// <summary>Retains binary mapped key data without inventing a text encoding.</summary>
    public readonly record struct BinaryId(byte[] Value);

    /// <summary>Retains the complete graph-instance key.</summary>
    public sealed record CompositeGraphKey(
        long Tenant,
        ScopeCode Scope
    );

    /// <summary>Retains the complete canonical node key.</summary>
    public sealed record CompositeNodeKey(
        byte Kind,
        string Family,
        BinaryId Id
    );

    /// <summary>Supplies the authoritative composite instance address.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CompositeInstance : INativeHostEntity
    {
        /// <summary>Gets or sets the tenant coordinate.</summary>
        public long Tenant { get; set; }

        /// <summary>Gets or sets the converted scope coordinate.</summary>
        public ScopeCode Scope { get; set; }
    }

    /// <summary>Supplies the complete native principal address.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CompositeNode : INativeHostEntity
    {
        /// <summary>Gets or sets the tenant coordinate.</summary>
        public long Tenant { get; set; }

        /// <summary>Gets or sets the converted scope coordinate.</summary>
        public ScopeCode Scope { get; set; }

        /// <summary>Gets or sets the native tinyint canonical family discriminator.</summary>
        public byte Kind { get; set; }

        /// <summary>Gets or sets the canonical family coordinate.</summary>
        public string Family { get; set; } = string.Empty;

        /// <summary>Gets or sets the binary identity coordinate.</summary>
        public BinaryId Id { get; set; }
    }

    /// <summary>Declares actual direct endpoint mappings for the same composite canonical domain.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CompositeEdge : INativeHostEntity
    {
        /// <summary>Gets or sets the physical original identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the tenant coordinate.</summary>
        public long Tenant { get; set; }

        /// <summary>Gets or sets the converted scope coordinate.</summary>
        public ScopeCode Scope { get; set; }

        /// <summary>Gets or sets the native source family discriminator.</summary>
        public byte FromKind { get; set; }

        /// <summary>Gets or sets the native target family discriminator.</summary>
        public byte ToKind { get; set; }

        /// <summary>Gets or sets the source family coordinate.</summary>
        public string FromFamily { get; set; } = string.Empty;

        /// <summary>Gets or sets the source binary coordinate.</summary>
        public BinaryId FromId { get; set; }

        /// <summary>Gets or sets the target family coordinate.</summary>
        public string ToFamily { get; set; } = string.Empty;

        /// <summary>Gets or sets the target binary coordinate.</summary>
        public BinaryId ToId { get; set; }
    }
}
