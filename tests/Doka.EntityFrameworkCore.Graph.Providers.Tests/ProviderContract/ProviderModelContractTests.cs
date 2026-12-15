namespace Doka.Graph.Providers.Tests;

/// <summary>Exercises composite and converted public mappings in an independent native model.</summary>
public sealed class ProviderModelContractTests
{
    private readonly ProviderDatabaseFixture _fixture;

    public ProviderModelContractTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Native schema creation preserves composite keys, typed codecs and graph-owned access paths.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task EnsureCreatedAsync_CompositeEnumAndConvertedKeys_CreateTheActualNativeSchema(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host =
            database.CreateContext<ModelContractContext<CompatibleMapping>>(options
                => new ModelContractContext<CompatibleMapping>(options));

        // Act
        var created = await host.Database.EnsureCreatedAsync(cancellationToken);
        var model = host.GetService<IDesignTimeModel>()
            .Model;

        var node = model.FindEntityType(typeof(ModelContractNode))!;
        var edge = model.FindEntityType(typeof(ModelContractEdge))!;
        var graph = host
            .Graph<ModelContractGraph>()
            .InGraph(1L);

        // Assert
        Assert.True(created);
        Assert.Equal(
            new[] { nameof(ModelContractNode.Kind), nameof(ModelContractNode.Id) },
            node.FindPrimaryKey()!.Properties.Select(property => property.Name));

        Assert.Equal(
            typeof(Guid),
            node.FindProperty(nameof(ModelContractNode.Id))!.GetTypeMapping()
                .Converter!.ProviderClrType);

        Assert.Equal(
            typeof(byte),
            node.FindProperty(nameof(ModelContractNode.Kind))!.GetTypeMapping()
                .Converter!.ProviderClrType);

        Assert.Contains(
            edge.GetForeignKeys(),
            foreign => foreign.Properties is [{ Name: nameof(ModelContractEdge.FromKind) }, _]);

        Assert.Contains(
            edge.GetForeignKeys(),
            foreign => foreign.Properties is [{ Name: nameof(ModelContractEdge.ToKind) }, _]);

        Assert.Contains(model.GetEntityTypes(), entity => entity.GetTableName() == "ModelGraphProofs");
        Assert.Contains(model.GetEntityTypes(), entity => entity.GetTableName() == "ModelAdjacencyScope");
        Assert.Contains(model.GetEntityTypes(), entity => entity.GetTableName() == "ModelWorkOwner");
        Assert.Contains(
            model
                .GetEntityTypes()
                .SelectMany(entity => entity.GetCheckConstraints()),
            check => check.Sql.Contains("IN (0, 1)", StringComparison.Ordinal));

        Assert.NotNull(graph);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    /// <summary>Actual providers can produce their native DDL without needing a live database connection.</summary>
    [Theory]
    [InlineData("postgres")]
    [InlineData("sqlite")]
    [InlineData("sqlserver")]
    public void GenerateCreateScript_OfflineModelCompilation_PreservesNativeScalarAndSchemaContracts(
        string provider
    )
    {
        // Arrange
        using var host = CreateOffline<CompatibleMapping>(provider);

        // Act
        var script = host.Database.GenerateCreateScript();
        var connectionState = host.Database.GetDbConnection()
            .State;

        // Assert
        Assert.Contains("ModelNodes", script, StringComparison.Ordinal);
        Assert.Contains("ModelEdges", script, StringComparison.Ordinal);
        Assert.Contains("ModelAdjacency", script, StringComparison.Ordinal);
        Assert.Contains("ModelWorkOwner", script, StringComparison.Ordinal);
        Assert.Equal(ConnectionState.Closed, connectionState);
    }

    /// <summary>A converter mismatch is rejected before opening a connection or attempting a schema mutation.</summary>
    [Theory]
    [InlineData("postgres")]
    [InlineData("sqlite")]
    [InlineData("sqlserver")]
    public void ProviderModelContract_IncompatibleNativeEndpointCodecs_FailBeforeDatabaseAccess(
        string provider
    )
    {
        // Arrange
        using var host = CreateOffline<IncompatibleMapping>(provider);

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => _ = host.Model);

        // Assert
        var mapping = Assert.IsType<GraphMappingException>(error);
        Assert.Equal(GraphMappingFailureReason.NativeFacetUnsupported, mapping.Reason);
    }

    private static ModelContractContext<TMapping> CreateOffline<TMapping>(
        string provider
    )
    {
        var builder = new DbContextOptionsBuilder<ModelContractContext<TMapping>>();

        switch (provider)
        {
            case "postgres":
                builder.UseNpgsql(
                    "Host=localhost;Database=unopened;Username=unused;Password=unused",
                    native => native
                        .SetPostgresVersion(15, 0)
                        .UseGraphs());

                break;
            case "sqlite":
                builder.UseSqlite("Data Source=:memory:", native => native.UseGraphs());
                break;
            case "sqlserver":
                builder.UseSqlServer(
                    "Server=localhost;Database=unopened;User Id=unused;Password=unused;"
                    + "TrustServerCertificate=true",
                    native => native
                        .UseCompatibilityLevel(150)
                        .UseGraphs());

                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(provider));
        }

        return new ModelContractContext<TMapping>(builder.Options);
    }

    private sealed class CompatibleMapping;

    private sealed class IncompatibleMapping;

    private sealed class ModelContractContext<TMapping> : DbContext
    {
        public ModelContractContext(
            DbContextOptions<ModelContractContext<TMapping>> options
        ) : base(options) { }

        protected override void OnModelCreating(
            ModelBuilder model
        )
        {
            ConfigureNodes(model);
            ConfigureEdges(model);
            ConfigureGraph(model);
        }

        private static void ConfigureNodes(
            ModelBuilder model
        )
        {
            var nodes = model.Entity<ModelContractNode>();
            nodes
                .ToTable("ModelNodes")
                .HasKey(row => new
                {
                    row.Kind,
                    row.Id,
                });

            nodes
                .Property(row => row.Kind)
                .HasConversion<byte>();

            nodes
                .Property(row => row.Id)
                .HasConversion(value => value.Value, value => new ModelContractId(value))
                .ValueGeneratedNever();
        }

        private static void ConfigureEdges(
            ModelBuilder model
        )
        {
            var edges = model.Entity<ModelContractEdge>();
            edges
                .ToTable("ModelEdges")
                .HasKey(row => row.Id);

            edges
                .Property(row => row.Id)
                .ValueGeneratedNever();

            edges
                .Property(row => row.Kind)
                .HasConversion<byte>();

            edges
                .Property(row => row.FromKind)
                .HasConversion<byte>();

            edges
                .Property(row => row.ToKind)
                .HasConversion<byte>();

            edges
                .Property(row => row.FromId)
                .HasConversion(value => value.Value, value => new ModelContractId(value));

            edges
                .Property(row => row.ToId)
                .HasConversion(value => value.Value, value => new ModelContractId(value));

            if (typeof(TMapping) == typeof(IncompatibleMapping))
            {
                // WHY: Same public key type with a different physical codec must not acquire
                // native endpoint equality merely because the CLR values have the same shape.
                edges
                    .Property(row => row.FromId)
                    .HasConversion(value => value.Value.ToString("D"), value => new ModelContractId(Guid.Parse(value)))
                    .HasMaxLength(36);
            }
        }

        private static void ConfigureGraph(
            ModelBuilder model
        )
        {
            var key = GraphKey.Components(
                (ModelContractKey value) => new
                {
                    value.Kind,
                    value.Id,
                },
                parts => new ModelContractKey(parts.Kind, parts.Id));

            model.HasGraph<ModelContractGraph>(graph =>
            {
                graph
                    .HasIdentity("providers.model-contract")
                    .FixedInstance(1L)
                    .IsMixed()
                    .IsMultigraph();

                graph.PrivateInstanceProofs(proof => proof
                    .Version()
                    .Incarnation()
                    .ToTable("ModelGraphProofs"));

                graph.Nodes<ModelContractNode>(node => node
                    .HasNodeKey(
                        key,
                        row => new
                        {
                            row.Kind,
                            row.Id,
                        })
                    .PrivateProofs(proof => proof
                        .Version()
                        .Incarnation()
                        .ToTable("ModelNodeProofs")));

                graph.Edges<ModelContractEdge>(edge => edge
                    .HasEdgeKey(row => row.Id)
                    .HasSource(
                        key,
                        row => new
                        {
                            Kind = row.FromKind,
                            Id = row.FromId,
                        })
                    .HasTarget(
                        key,
                        row => new
                        {
                            Kind = row.ToKind,
                            Id = row.ToId,
                        })
                    .HasKind(row => row.Kind)
                    .PrivateProofs(proof => proof
                        .Version()
                        .Incarnation()
                        .ToTable("ModelEdgeProofs")));

                graph.UseInstalledWorksets("ModelWork");
                graph.Adjacency(storage => storage
                    .ToTables("ModelAdjacency")
                    .CompactNodeReferences());
            });
        }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class ModelContractGraph : GraphAccess<long, ModelContractKey, long>;

    private readonly record struct ModelContractId(Guid Value);

    private readonly record struct ModelContractKey(
        ModelContractKind Kind,
        ModelContractId Id
    );

    // WHY: The members define the value domain of the mapped Kind columns.
    private enum ModelContractKind : byte
    {
        // WHY: User is one value of the mapped Kind column domain; the test never names it directly.
        // ReSharper disable once UnusedMember.Local
        User,

        // WHY: Group is one value of the mapped Kind column domain; the test never names it directly.
        // ReSharper disable once UnusedMember.Local
        Group,
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class ModelContractNode
    {
        public ModelContractKind Kind { get; set; }
        public ModelContractId Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class ModelContractEdge
    {
        public long Id { get; set; }
        public EdgeKind Kind { get; set; }
        public ModelContractKind FromKind { get; set; }
        public ModelContractId FromId { get; set; }
        public ModelContractKind ToKind { get; set; }
        public ModelContractId ToId { get; set; }
    }
}
