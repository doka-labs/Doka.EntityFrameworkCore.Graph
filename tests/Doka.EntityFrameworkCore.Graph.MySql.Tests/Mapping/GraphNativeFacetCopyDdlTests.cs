namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Separates bare-provider native facets from additional Graph-owned copies without database IO.</summary>
public sealed class GraphNativeFacetCopyDdlTests
{
    private const string UnopenedConnectionString =
        "Server=localhost;Database=unopened;User Id=unused;Password=unused;GuidFormat=Binary16";

    private static readonly AsyncLocal<IFacetDriftProbe?> s_currentDrift = new();

    /// <summary>Gets each selected native dialect and the finite/binary column profiles.</summary>
    public static TheoryData<string, string> Cases
    {
        get
        {
            var cases = new TheoryData<string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, "enum");
                cases.Add(target.Alias, "set");
                cases.Add(target.Alias, "binary");
            }

            return cases;
        }
    }

    /// <summary>Gets mutations of the exact copied native declaration after native facet qualification.</summary>
    public static TheoryData<string, bool> DeclarationDrifts
    {
        get
        {
            var cases = new TheoryData<string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, false);
                cases.Add(target.Alias, true);
            }

            return cases;
        }
    }

    /// <summary>Gets finite declarations whose inline native provenance must survive generated models.</summary>
    public static TheoryData<string, string> RestoreCases
    {
        get
        {
            var cases = new TheoryData<string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, "enum");
                cases.Add(target.Alias, "set");
            }

            return cases;
        }
    }

    /// <summary>Bare Doka receives no Graph registration or declaration and keeps each native facet singular.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public void GenerateCreateScript_BareDokaFiniteAndBinaryFacets_GenerateWithoutGraph(
        string target,
        string profile
    )
    {
        // Arrange
        using var context = Create<NoGraph>(target, profile);

        // Act
        var script = context.Database.GenerateCreateScript();
        var model = context.GetService<IDesignTimeModel>()
            .Model;

        // Assert
        AssertFacetDeclarations(model);
        Assert.DoesNotContain("COLLATE utf8mb4_bin COLLATE", script, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(
            ConnectionState.Closed,
            context.Database.GetDbConnection()
                .State);

        TestContext.Current.TestOutputHelper?.WriteLine(script);
    }

    /// <summary>Graph copies preserve native comparison without duplicate facets or binary collations.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public void GenerateCreateScript_GraphOwnedFacetCopies_GenerateOneQualifiedNativeDomain(
        string target,
        string profile
    )
    {
        // Arrange
        using var context = Create<WithGraph>(target, profile);

        // Act
        var script = context.Database.GenerateCreateScript();
        var model = context.GetService<IDesignTimeModel>()
            .Model;

        // Assert
        AssertFacetDeclarations(model);
        Assert.DoesNotContain("COLLATE utf8mb4_bin COLLATE", script, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("CopyAdj", script, StringComparison.Ordinal);
        Assert.Contains("CopyWork", script, StringComparison.Ordinal);
        Assert.Equal(
            ConnectionState.Closed,
            context.Database.GetDbConnection()
                .State);

        TestContext.Current.TestOutputHelper?.WriteLine(script);
    }

    /// <summary>An inline certificate cannot authorize a changed copied type or inline collation.</summary>
    [Theory]
    [MemberData(nameof(DeclarationDrifts))]
    public void GenerateCreateScript_ChangedCopiedNativeDeclaration_IsRejectedBeforeSchemaGeneration(
        string target,
        bool collation
    )
    {
        // Arrange
        using var transport = new MySqlConnection(UnopenedConnectionString);
        using var context = collation
            ? Create<ChangedCollation>(target, "enum", transport: transport)
            : Create<ChangedType>(target, "enum", transport: transport);

        s_currentDrift.Value = null;

        try
        {
            // Act
            // WHY: Record.Exception invokes this check synchronously before the captured resource is disposed.
            // ReSharper disable once AccessToDisposedClosure
            var failure = Record.Exception(() => context.Database.GenerateCreateScript());

            // Assert
            var probe = Assert.IsType<IFacetDriftProbe>(s_currentDrift.Value, exactMatch: false);
            Assert.True(probe.Triggered);
            Assert.True(probe.CaptureImmediatelyFollows);
            Assert.True(probe.CachedMappingPreserved);
            Assert.Equal("enum('A','B') CHARACTER SET utf8mb4 COLLATE utf8mb4_bin", probe.Before);
            Assert.Equal(
                collation
                    ? "enum('A','B') CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci"
                    : "varchar(8)",
                probe.After);

            Assert.Equal(
                GraphMappingFailureReason.InvalidManifest,
                Assert.IsType<GraphMappingException>(failure)
                    .Reason);

            Assert.Equal(ConnectionState.Closed, transport.State);
        }
        finally
        {
            s_currentDrift.Value = null;
        }
    }

    /// <summary>Restored snapshots retain inline character domains without phantom migration changes.</summary>
    [Theory]
    [MemberData(nameof(RestoreCases))]
    public async Task CompileAsync_InlineFacetProvenance_SurvivesGeneratedSnapshotRestore(
        string target,
        string profile
    )
    {
        // Arrange
        await using var context = Create<WithGraph>(target, profile);
        var design = context.GetService<IDesignTimeModel>()
            .Model;

        var expected = GraphModelMapping.Get(design, typeof(FacetGraph<string>));
        await using var services = GraphWorksetModelTests.DesignServices(context);
        using var compiler = new GraphCompilerDriver();
        var source = services
            .GetRequiredService<IMigrationsCodeGeneratorSelector>()
            .Select("C#")
            .GenerateSnapshot("Doka.Graph.FacetCopies.Generated", context.GetType(), "FacetCopySnapshot", design);

        // Act
        var compilation = await compiler.CompileAsync(
            new Dictionary<string, string>
            {
                ["FacetCopySnapshot.cs"] = source,
            },
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var type = compilation
            .Load()
            .GetType("Doka.Graph.FacetCopies.Generated.FacetCopySnapshot")!;

        var snapshot = (ModelSnapshot)Activator.CreateInstance(type, nonPublic: true)!;
        var restored = context
            .GetService<IModelRuntimeInitializer>()
            .Initialize(snapshot.Model, designTime: true);

        var differences = context
            .GetService<IMigrationsModelDiffer>()
            .GetDifferences(design.GetRelationalModel(), restored.GetRelationalModel());

        // Assert
        Assert.Equal(0, compilation.ExitCode);
        Assert.Equal(GraphManifest.StorageFormat, expected.StorageShape!.Format);
        Assert.Empty(differences);

        // WHY: EF migration snapshots omit HasNoKey; they are migration metadata, while the
        // separately generated UseModel case verifies the actual executable Graph binding.
        Assert.Equal(
            design.FindAnnotation("Doka:Graph:Manifest")!.Value,
            restored.FindAnnotation("Doka:Graph:Manifest")!.Value);

        Assert.Equal(NativeFacetShape(design), NativeFacetShape(restored));
        AssertFacetDeclarations(restored);
        Assert.Equal(
            ConnectionState.Closed,
            context.Database.GetDbConnection()
                .State);
    }

    /// <summary>Compiled runtime bindings retain the same finite native facts and validate copied addresses.</summary>
    [Theory]
    [MemberData(nameof(RestoreCases))]
    public async Task GenerateModel_InlineFacetProvenance_SurvivesCompiledModelRestore(
        string target,
        string profile
    )
    {
        // Arrange
        await using var context = Create<WithGraph>(target, profile);
        var design = context.GetService<IDesignTimeModel>()
            .Model;

        var expected = GraphModelMapping.Get(design, typeof(FacetGraph<string>));
        await using var services = GraphWorksetModelTests.DesignServices(context);
        using var compiler = new GraphCompilerDriver();
        var options = new CompiledModelCodeGenerationOptions
        {
            ContextType = context.GetType(),
            ModelNamespace = "Doka.Graph.FacetCopies.Compiled",
            Language = "C#",
            UseNullableReferenceTypes = true,
        };

        // Act
        var sources = services
            .GetRequiredService<ICompiledModelCodeGeneratorSelector>()
            .Select(options)
            .GenerateModel(design, options);

        var compilation = await compiler.CompileAsync(
            sources.ToDictionary(file => file.Path, file => file.Code),
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var type = compilation
            .Load()
            .GetTypes()
            .Single(candidate => typeof(IModel).IsAssignableFrom(candidate)
                && candidate.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static) is not null);

        var restored = (IModel)type.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)!
            .GetValue(null)!;

        await using var compiled = Create<WithGraph>(target, profile, restored);
        var actual = GraphModelMapping.Get(compiled.Model, typeof(FacetGraph<string>));
        actual.Workset.ValidateAddresses(actual);

        // Assert
        Assert.Equal(0, compilation.ExitCode);
        Assert.Equal(GraphManifest.StorageFormat, expected.StorageShape!.Format);
        Assert.Same(restored, compiled.Model);
        Assert.Equal(expected.NativeFacts!.Properties, actual.NativeFacts!.Properties);
        Assert.Equal(
            design.FindAnnotation("Doka:Graph:Manifest")!.Value,
            restored.FindAnnotation("Doka:Graph:Manifest")!.Value);

        Assert.Equal(
            ConnectionState.Closed,
            context.Database.GetDbConnection()
                .State);
    }

    private static void AssertFacetDeclarations(
        IModel model
    )
    {
        foreach (var property in model
            .GetEntityTypes()
            .SelectMany(entity => entity.GetProperties()))
        {
            var mapping = property.GetRelationalTypeMapping();

            if ((mapping.Converter?.ProviderClrType ?? mapping.ClrType) == typeof(byte[]))
            {
                Assert.Null(property.GetCollation());
            }
            else if (MySqlGraphFiniteTextFacetReader.TryRead(mapping.StoreType.AsSpan(), out var finite)
                && finite.DeclaredCollation is not null)
            {
                Assert.Null(property.GetCollation());
            }
        }
    }

    private static string[] NativeFacetShape(
        IModel model
    ) => model
        .GetEntityTypes()
        .SelectMany(entity => entity
            .GetProperties()
            .Select(property => string.Join(
                "|",
                new object?[]
                {
                    entity.Name,
                    entity.GetTableName(),
                    entity.GetSchema(),
                    entity.GetViewName(),
                    property.Name,
                    property.GetColumnType(),
                    property.IsNullable,
                    property.GetMaxLength(),
                    property.GetPrecision(),
                    property.GetScale(),
                    property.IsUnicode(),
                    property.IsFixedLength(),
                    property.GetCollation(),
                    string.Join(
                        ",",
                        property
                            .GetAnnotations()
                            .Where(annotation =>
                                annotation.Name.Contains("CharSet", StringComparison.Ordinal)
                                || annotation.Name.Contains("CharacterSet", StringComparison.Ordinal))
                            .OrderBy(annotation => annotation.Name, StringComparer.Ordinal)
                            .Select(annotation => annotation.Name + "=" + annotation.Value)),
                })))
        .Order(StringComparer.Ordinal)
        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    private static DbContext Create<TGraph>(
        string target,
        string profile,
        IModel? model = null,
        MySqlConnection? transport = null
    ) => profile switch
    {
        "enum" => Create<string, EnumDomain, TGraph>(target, model, transport),
        "set" => Create<string, SetDomain, TGraph>(target, model, transport),
        "binary" => Create<byte[], BinaryDomain, TGraph>(target, model, transport),
        _ => throw new ArgumentOutOfRangeException(nameof(profile)),
    };

    private static FacetContext<TKey, TDomain, TGraph> Create<TKey, TDomain, TGraph>(
        string target,
        IModel? model = null,
        MySqlConnection? transport = null
    )
        where TKey : notnull
    {
        var options = new DbContextOptionsBuilder<FacetContext<TKey, TDomain, TGraph>>();
        var version = MariaDbTarget
            .Selected()
            .Single(selected => selected.Alias == target)
            .NativeVersion;

        if (transport is null)
        {
            options.UseMySql(UnopenedConnectionString, version, ConfigureNative);
        }
        else
        {
            options.UseMySql(transport, version, ConfigureNative);
        }

        if (typeof(TGraph) == typeof(ChangedType)
            || typeof(TGraph) == typeof(ChangedCollation))
        {
            var registration = options.Options.FindExtension<GraphOptionsExtension>()
                ?? throw new InvalidOperationException("The native graph registration is absent from this fixture.");

            // WHY: Select the delegating test convention through Graph's actual registration seam.
            // An unobserved service replacement cannot prove that the native finalization phase ran.
            ((IDbContextOptionsBuilderInfrastructure)options).AddOrUpdateExtension(
                new GraphOptionsExtension(
                    registration.ProviderPolicyType,
                    registration.QueryDefaults,
                    registration.QueryLimits,
                    registration.QueryExecutorType,
                    typeof(DriftPlugin<TGraph>),
                    registration.ReferenceProviderType,
                    registration.MutationExecutorType,
                    registration.HostProofRegistrationType));
        }

        if (model is not null)
        {
            options.UseModel(model);
        }

        var provider = NativeServiceProviderOwner.Build(options.Options);

        try
        {
            options.UseInternalServiceProvider(provider);

            return new FacetContext<TKey, TDomain, TGraph>(options.Options, provider);
        }
        catch
        {
            provider.Dispose();

            throw;
        }

        static void ConfigureNative(
            MySqlDbContextOptionsBuilder native
        )
        {
            if (typeof(TGraph) != typeof(NoGraph))
            {
                native.UseGraphs();
            }
        }
    }

    /// <summary>Exposes an independent native Host model to the C# snapshot and runtime-model generators.</summary>
    public sealed class FacetContext<TKey, TDomain, TGraph>
        : DbContext
        where TKey : notnull
    {
        private ServiceProvider? _ownedServices;

        /// <summary>Initializes the service with the borrowed Host context.</summary>
        /// <param name="options">The selected native provider options.</param>
        public FacetContext(
            DbContextOptions<FacetContext<TKey, TDomain, TGraph>> options
        )
            : base(options) { }

        /// <summary>Owns the native services selected by the offline profile factory.</summary>
        internal FacetContext(
            DbContextOptions<FacetContext<TKey, TDomain, TGraph>> options,
            ServiceProvider ownedServices
        ) : this(options)
        {
            _ownedServices = ownedServices;
        }

        /// <inheritdoc />
        public override void Dispose()
        {
            try
            {
                base.Dispose();
            }
            finally
            {
                Interlocked
                    .Exchange(ref _ownedServices, null)
                    ?.Dispose();
            }
        }

        /// <inheritdoc />
        public override async ValueTask DisposeAsync()
        {
            try
            {
                await base.DisposeAsync();
            }
            finally
            {
                if (Interlocked.Exchange(ref _ownedServices, null) is { } services)
                {
                    await services.DisposeAsync();
                }
            }
        }

        /// <inheritdoc />
        protected override void OnModelCreating(
            ModelBuilder modelBuilder
        )
        {
            modelBuilder
                .HasCharSet("utf8mb4")
                .UseCollation("utf8mb4_bin");

            var columnType = true switch
            {
                _ when typeof(TDomain) == typeof(BinaryDomain) => "varbinary(16)",
                _ when typeof(TDomain) == typeof(EnumDomain) =>
                    "enum('A','B') CHARACTER SET utf8mb4 COLLATE utf8mb4_bin",
                _ => "set('A','B') CHARACTER SET utf8mb4 COLLATE utf8mb4_bin",
            };

            var nodes = modelBuilder.Entity<FacetNode<TKey>>();
            nodes
                .ToTable("CopyNodes")
                .UseStorageEngine("InnoDB")
                .HasKey(node => node.Id);

            nodes
                .Property(node => node.Id)
                .ValueGeneratedNever();

            nodes
                .Property(node => node.Value)
                .HasColumnType(columnType)
                .IsRequired();

            var edges = modelBuilder.Entity<FacetEdge<TKey>>();
            edges
                .ToTable("CopyEdges")
                .UseStorageEngine("InnoDB")
                .HasKey(edge => edge.Id);

            edges
                .Property(edge => edge.Id)
                .ValueGeneratedNever();

            edges
                .Property(edge => edge.Source)
                .HasColumnType(columnType)
                .IsRequired();

            edges
                .Property(edge => edge.Target)
                .HasColumnType(columnType)
                .IsRequired();

            if (typeof(TGraph) != typeof(NoGraph))
            {
                modelBuilder.HasGraph<FacetGraph<TKey>>(graph =>
                {
                    graph
                        .HasIdentity("native.facet.copy")
                        .FixedInstance(1L)
                        .IsDirected();

                    graph.Nodes<FacetNode<TKey>>(node => node.HasNodeKey(row => row.Value));
                    graph.Edges<FacetEdge<TKey>>(edge => edge
                        .HasSource(row => row.Source)
                        .HasTarget(row => row.Target));

                    graph.Adjacency(adjacency => adjacency.ToTables("CopyAdj"));
                    graph.UseInstalledWorksets("CopyWork");
                });
            }
        }
    }

    /// <summary>Names the copied native identity contract used by generated model bindings.</summary>
    public sealed class FacetGraph<TKey> : GraphAccess<long, TKey>
        where TKey : notnull
    {
        /// <summary>Declares the actual Host node type to the closed generated-model type inventory.</summary>
        public FacetNode<TKey>? KnownNode => null;

        /// <summary>Declares the actual Host original type to the closed generated-model type inventory.</summary>
        public FacetEdge<TKey>? KnownOriginal => null;
    }

    private sealed class NoGraph;

    /// <summary>Selects the production Graph conventions for generated-model controls.</summary>
    public sealed class WithGraph;

    private sealed class ChangedType;

    private sealed class ChangedCollation;

    /// <summary>Selects the explicit native ENUM declaration.</summary>
    public sealed class EnumDomain;

    /// <summary>Selects the explicit native SET declaration.</summary>
    public sealed class SetDomain;

    private sealed class BinaryDomain;

    private interface IFacetDriftProbe
    {
        bool Triggered { get; }
        bool CaptureImmediatelyFollows { get; }
        bool CachedMappingPreserved { get; }
        string? Before { get; }
        string? After { get; }
    }

    private sealed class DriftPlugin<TDrift>
        : IConventionSetPlugin, IFacetDriftProbe
    {
        private readonly MySqlGraphWorksetModelPolicy _native;

        /// <summary>Keeps the production native pipeline and adds only the final adversarial mutation.</summary>
        public DriftPlugin(
            IRelationalTypeMappingSource mappings,
            IEnumerable<IGraphProviderModelPolicy> policies
        )
        {
            _native = new MySqlGraphWorksetModelPolicy(mappings, policies);
        }

        public ConventionSet ModifyConventions(
            ConventionSet conventions
        )
        {
            _native.ModifyConventions(conventions);
            var capture = conventions.ModelFinalizingConventions.FindIndex(item => item is GraphModelCaptureConvention);
            conventions.ModelFinalizingConventions.Insert(capture, new DriftConvention<TDrift>(this));
            CaptureImmediatelyFollows = conventions.ModelFinalizingConventions[capture + 1]
                is GraphModelCaptureConvention;

            return conventions;
        }

        public bool Triggered { get; private set; }
        public bool CaptureImmediatelyFollows { get; private set; }
        public bool CachedMappingPreserved { get; private set; }
        public string? Before { get; private set; }
        public string? After { get; private set; }

        internal void Record(
            string? before,
            string? after,
            bool cachedMappingPreserved
        )
        {
            Before = before;
            After = after;
            CachedMappingPreserved = cachedMappingPreserved;
            Triggered = true;
            s_currentDrift.Value = this;
        }
    }

    private sealed class DriftConvention<TDrift>
        : IModelFinalizingConvention
    {
        private readonly DriftPlugin<TDrift> _probe;

        public DriftConvention(
            DriftPlugin<TDrift> probe
        )
        {
            _probe = probe;
        }

        public void ProcessModelFinalizing(
            IConventionModelBuilder builder,
            IConventionContext<
                IConventionModelBuilder> context
        )
        {
            var model = builder.Metadata;
            var definition = GraphModelCompiler
                .Bind(model, GraphDeclarationStore.Get((IMutableModel)model))
                .Single();

            var node = definition.Sources.Single(source => source.Kind is GraphSourceKind.Node);
            var addressName = GraphWorksetDescriptor.Name(definition.Identity)
                + ":Address:"
                + GraphWorksetDescriptor.Name(node.EntityType.Name);

            var alias = GraphWorksetDescriptor
                .NativeReadLayout(definition, node)
                .Single(field => field.Origin.Name == nameof(FacetNode<string>.Value))
                .Alias;

            var field = model.FindEntityType(addressName)!.FindProperty(alias)!;
            var mapping = Assert.IsType<RelationalTypeMapping>(field.FindTypeMapping(), exactMatch: false);
            var before = field.GetColumnType();
            ((IMutableProperty)field).SetColumnType(
                typeof(TDrift) == typeof(ChangedCollation)
                    ? "enum('A','B') CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci"
                    : "varchar(8)");

            // WHY: A later Host convention can retain a compatible cached mapping while changing
            // the actual declaration. The inline certificate must still require byte-identical text.
            ((IMutableProperty)field).SetTypeMapping(mapping);
            var changed = Assert.IsType<string>(
                field.FindAnnotation(RelationalAnnotationNames.ColumnType)
                    ?.Value);

            _probe.Record(before, changed, ReferenceEquals(mapping, field.FindTypeMapping()));
        }
    }

    /// <summary>Stores a native finite canonical identity independently of its physical key.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class FacetNode<TKey>
        where TKey : notnull
    {
        /// <summary>Gets or sets the physical Host identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the canonical node value.</summary>
        public required TKey Value { get; set; }
    }

    /// <summary>Stores direct endpoints with the exact same native finite declarations as the nodes.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class FacetEdge<TKey>
        where TKey : notnull
    {
        /// <summary>Gets or sets the physical original identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the canonical source value.</summary>
        public required TKey Source { get; set; }

        /// <summary>Gets or sets the canonical target value.</summary>
        public required TKey Target { get; set; }
    }
}
