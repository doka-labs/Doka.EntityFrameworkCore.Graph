namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Checks migration-managed observed storage without opening a database.</summary>
public sealed class GraphInstalledObservedModelTests
{
    // WHY: These finite name/key inputs are only read or copied; reuse their arrays across cases.
    private static readonly string[] s_namesL0 = ["L0"];
    private static readonly string[] s_namesOperationId = ["OperationId"];
    private static readonly string[] s_namesOperationIdSequence = ["OperationId", "Sequence"];
    private static readonly string[] s_namesP0 = ["P0"];

    /// <summary>Installs only actual consumed sources and preserves operation-scoped physical multiplicity.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GetDifferences_InstalledInventory_IsFiniteAndHasNoGlobalSourceOrCanonicalUniqueness(
        bool installed
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => Configure(model, installed, "plain", unused: true));
        var definition = OfflineModelFixture.Descriptor<InstalledGraph>(context);

        // Act
        var entities = definition.Workset.InstalledObservedEntities.ToArray();
        var migration = context
            .GetService<IMigrationsModelDiffer>()
            .GetDifferences(
                null,
                context
                    .GetService<IDesignTimeModel>()
                    .Model
                    .GetRelationalModel());

        var stored = installed
            ? Installed(definition)
            : null;

        // Assert
        Assert.Equal(
            installed
                ? 2
                : 0,
            entities.Length);

        var unused = definition.Sources.Single(source => source.Metadata.ClrType == typeof(UnusedNode));
        Assert.DoesNotContain(
            entities,
            entity =>
                entity.Name == definition.Workset.ObservedEntityName(unused.Path));

        Assert.Equal(
            installed
                ? 4
                : 0,
            definition.Workset.NodeStorageEntities.Count());

        Assert.Null(definition.PrivateInstanceProofs);
        Assert.All(definition.Sources, source => Assert.Null(source.PrivateProofs));
        Assert.Empty(definition.HostReadProofs);
        Assert.Empty(definition.Workset.LiteralCarriers);

        if (stored is not null)
        {
            Assert.Equal(GraphManifest.StorageFormat, definition.StorageShape!.Format);
            Assert.Equal(
                s_namesOperationId,
                stored.Owner.FindPrimaryKey()!.Properties.Select(field => field.Name));

            Assert.Equal(
                s_namesOperationIdSequence,
                stored.Rows.FindPrimaryKey()!.Properties.Select(field => field.Name));

            Assert.Single(stored.Rows.GetKeys());
            Assert.All(stored.Rows.GetIndexes(), index => Assert.False(index.IsUnique));
            Assert.Same(stored.SourceIndex, stored.PrincipalIndex);
            Assert.Equal(s_namesL0, stored.SourceIndex.Properties.Select(field => field.Name));
            Assert.Equal(s_namesP0, stored.CanonicalIndex!.Properties.Select(field => field.Name));
            Assert.All(
                stored.Rows.GetIndexes(),
                index =>
                    Assert.DoesNotContain(index.Properties, field => field.Name == "OperationId"));

            Assert.Same(
                stored.Owner,
                Assert.Single(stored.Rows.GetForeignKeys())
                    .PrincipalEntityType);

            Assert.Equal(
                DeleteBehavior.Cascade,
                Assert.Single(stored.Rows.GetForeignKeys())
                    .DeleteBehavior);

            Assert.Equal(
                stored.Observed.Fields.Select(field => field.Carrier.Name),
                stored.StoredFields.Select(field => field.GetColumnName()));

            Assert.All(
                entities.SelectMany(entity => entity.GetProperties()),
                field =>
                    Assert.Equal(ValueGenerated.Never, field.ValueGenerated));

            Assert.Contains(
                migration.OfType<CreateTableOperation>(),
                table => table.Name == stored.Rows.GetTableName() && table.UniqueConstraints.Count == 0);
        }
        else
        {
            Assert.DoesNotContain(
                migration.OfType<CreateTableOperation>(),
                table => table.Name.Contains("Observed", StringComparison.Ordinal));
        }

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>A complete maximal source key retains an unprefixed lookup instead of shrinking the source.</summary>
    [Fact]
    public void ObservedLayout_Full3072ByteSourceTuple_KeepsItsExactNonuniqueUnprefixedIndex()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(ConfigureWide);
        var definition = OfflineModelFixture.Descriptor<WideGraph>(context);
        var dependent = definition.Sources.Single(source => source.Kind is GraphSourceKind.Edge);

        // Act
        var observed = GraphWorksetDescriptor.ObservedLayout(definition, dependent, dependent.SourceKey!);
        var stored = definition.Workset.InstalledObserved(observed);

        // Assert
        var source = Assert.Single(stored.SourceIndex.Properties);
        Assert.Equal(3072, source.GetMaxLength());
        Assert.Equal(
            3072,
            observed
                .Fields[observed.PrimaryKey[0]]
                .Origin
                .GetMaxLength());

        Assert.Equal("L0", source.Name);
        Assert.False(stored.SourceIndex.IsUnique);
        Assert.DoesNotContain(stored.SourceIndex.Properties, field => field.Name == "OperationId");
        Assert.Equal(
            "varbinary(3072)",
            source.GetRelationalTypeMapping()
                .StoreType);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Preserves the narrow provider-required timestamp default and actual source NULL domains.</summary>
    [Theory]
    [InlineData("timestamp")]
    [InlineData("nullable-timestamp")]
    public void Installed_Timestamp_DefaultsAreRetainedProviderFactsWithoutSourceBusinessProducers(
        string mode
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => Configure(model, true, mode));
        var definition = OfflineModelFixture.Descriptor<InstalledGraph>(context);

        // Act
        var stored = Installed(definition);
        var ordinal = stored
            .Observed
            .Fields
            .Select((field, index) => (field, index))
            .Single(item => item.field.Origin.Name == nameof(Node.Stamp))
            .index;

        var field = stored.StoredFields[ordinal];
        var fact = definition.NativeFacts!.Properties.Single(value =>
            value.EntityName == stored.Rows.Name && value.PropertyName == field.Name);

        // Assert
        Assert.Equal(mode is "nullable-timestamp", field.IsNullable);
        Assert.Equal(
            mode is "timestamp"
                ? "'2000-01-01 00:00:00'"
                : null,
            fact.ExpectedStagingDefaultSql);

        Assert.Equal(ValueGenerated.Never, field.ValueGenerated);
        Assert.Null(field.FindAnnotation(RelationalAnnotationNames.ComputedColumnSql));
        Assert.Null(field.FindAnnotation(RelationalAnnotationNames.DefaultValue));
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Snapshot, migration and compiled profiles retain the installed layout and default facts.</summary>
    [Theory]
    [InlineData("plain")]
    [InlineData("timestamp")]
    [InlineData("nullable-timestamp")]
    public async Task CompileAsync_SnapshotAndCompiledModels_PreserveInstalledStorageWithoutPrivateProofs(
        string mode
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var ordinary = fixture.Create(model => Configure(model, true, mode));
        var expected = OfflineModelFixture.Descriptor<InstalledGraph>(ordinary);
        var design = ordinary.GetService<IDesignTimeModel>()
            .Model;

        await using var services = GraphModelParityTests.DesignServices(ordinary);
        using var compiler = new GraphCompilerDriver();
        var files = Generate(ordinary, services);
        var snapshotCode = services
            .GetRequiredService<IMigrationsCodeGeneratorSelector>()
            .Select("C#")
            .GenerateSnapshot("GraphAcceptance.InstalledObserved", typeof(MappingContext), "ObservedSnapshot", design);

        // Act
        var compiled = await compiler.CompileAsync(
            files,
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        await using var restored = fixture.Create(model: ReadModel(compiled.Load()));
        var actual = OfflineModelFixture.Descriptor<InstalledGraph>(restored);
        var snapshot = await compiler.CompileAsync(
            new Dictionary<string, string> { ["Snapshot.cs"] = snapshotCode },
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var snapshotType = snapshot
            .Load()
            .GetType("GraphAcceptance.InstalledObserved.ObservedSnapshot")!;

        var snapshotModel = ((ModelSnapshot)Activator.CreateInstance(snapshotType, nonPublic: true)!).Model;
        var initialized = ordinary
            .GetService<IModelRuntimeInitializer>()
            .Initialize(snapshotModel, designTime: true);

        var differences = ordinary
            .GetService<IMigrationsModelDiffer>()
            .GetDifferences(design.GetRelationalModel(), initialized.GetRelationalModel());

        var before = Installed(expected);
        var after = Installed(actual);

        // Assert
        Assert.True(compiled.ExitCode == 0, compiled.Output);
        Assert.True(snapshot.ExitCode == 0, snapshot.Output);
        Assert.Empty(differences);
        Assert.Equal(expected.StorageShape, actual.StorageShape);
        Assert.Equal(before.Owner.GetTableName(), after.Owner.GetTableName());
        Assert.Equal(before.Rows.GetTableName(), after.Rows.GetTableName());
        Assert.Equal(before.StoredFields.Select(FieldShape), after.StoredFields.Select(FieldShape));
        Assert.Equal(
            before
                .Rows
                .GetIndexes()
                .Select(IndexShape)
                .Order(StringComparer.Ordinal),
            after
                .Rows
                .GetIndexes()
                .Select(IndexShape)
                .Order(StringComparer.Ordinal));

        Assert.Equal(
            expected.NativeFacts!.Properties.Where(field => field.ExpectedStagingDefaultSql is not null),
            actual.NativeFacts!.Properties.Where(field => field.ExpectedStagingDefaultSql is not null));

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Rejects genuine generated storage drift before an installed capability can be created.</summary>
    [Theory]
    [InlineData("alias")]
    [InlineData("codec")]
    [InlineData("source-unique")]
    [InlineData("owner-missing")]
    [InlineData("rows-missing")]
    [InlineData("storage-missing")]
    [InlineData("default")]
    public async Task Descriptor_GeneratedInstalledStorageDrift_IsRejectedBeforeBinding(
        string variant
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var ordinary = fixture.Create(model => Configure(model, true, "timestamp"));
        var definition = OfflineModelFixture.Descriptor<InstalledGraph>(ordinary);
        var expected = Installed(definition);
        await using var services = GraphModelParityTests.DesignServices(ordinary);
        using var compiler = new GraphCompilerDriver();
        var files = Generate(ordinary, services);

        if (variant is "owner-missing" or "rows-missing")
        {
            var name = variant is "owner-missing"
                ? expected.Owner.Name
                : expected.Rows.Name;

            files = files.ToDictionary(
                file => file.Key,
                file => file.Value.Replace(
                    "\"" + name + "\"",
                    "\"LostInstalledObservedRole\"",
                    StringComparison.Ordinal));
        }

        var compilation = await compiler.CompileAsync(
            files,
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        await using var restored = fixture.Create(model: ReadModel(compilation.Load()));
        var runtime = restored.Model;

        if (variant is not ("owner-missing" or "rows-missing"))
        {
            var rows = (RuntimeEntityType)runtime.FindEntityType(expected.Rows.Name)!;
            var canonical = (RuntimeProperty)rows.FindProperty(expected.CanonicalIndex!.Properties[0].Name)!;

            switch (variant)
            {
                case "alias":
                    canonical.SetAnnotation(RelationalAnnotationNames.ColumnName, "ForeignAlias");
                    break;
                case "codec":
                    canonical.TypeMapping = canonical
                        .GetRelationalTypeMapping()
                        .WithComposedConverter(
                            new ValueConverter<int, int>(value => value + 1, value => value - 1));

                    break;
                case "source-unique":
                    rows.AddKey(
                        expected
                            .SourceIndex
                            .Properties
                            .Select(field =>
                                (RuntimeProperty)rows.FindProperty(field.Name)!)
                            .ToArray());

                    break;
                case "storage-missing":
                    var manifest = JsonNode.Parse(
                        (string)runtime.FindAnnotation(GraphManifest.AnnotationName)!.Value!)!;

                    manifest[1]![0]![17] = null;
                    ((RuntimeModel)runtime).SetAnnotation(GraphManifest.AnnotationName, manifest.ToJsonString());
                    break;
                case "default":
                    var stamp = expected.StoredFields.Single(field => field.GetRelationalTypeMapping()
                            .StoreTypeNameBase
                        == "timestamp");

                    ((RuntimeProperty)rows.FindProperty(stamp.Name)!).SetAnnotation(
                        RelationalAnnotationNames.DefaultValueSql,
                        "CURRENT_TIMESTAMP(6)");

                    break;
            }
        }

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => OfflineModelFixture.Descriptor<InstalledGraph>(restored));

        // Assert
        Assert.True(compilation.ExitCode == 0, compilation.Output);
        Assert.Equal(
            GraphMappingFailureReason.InvalidManifest,
            Assert.IsType<GraphMappingException>(failure)
                .Reason);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    private static GraphInstalledObservedLayout Installed(
        GraphModelDescriptor definition
    )
    {
        var dependent = definition.Sources.Single(source => source.Kind is GraphSourceKind.Edge);

        return definition.Workset.InstalledObserved(
            GraphWorksetDescriptor.ObservedLayout(
                definition,
                dependent,
                dependent.SourceKey!));
    }

    private static object FieldShape(
        IProperty field
    ) => (field.Name, field.GetColumnName(), field.ClrType, field.IsNullable, field.GetMaxLength(),
        field.GetRelationalTypeMapping()
            .StoreType, field.ValueGenerated);

    private static string IndexShape(
        IIndex index
    ) => string.Join(",", index.Properties.Select(field => field.Name)) + ":" + index.IsUnique;

    private static Dictionary<string, string> Generate(
        MappingContext context,
        ServiceProvider services
    )
    {
        var options = new CompiledModelCodeGenerationOptions
        {
            ContextType = typeof(MappingContext),
            ModelNamespace = "GraphAcceptance.InstalledObserved",
            Language = "C#",
            UseNullableReferenceTypes = true,
        };

        return services
            .GetRequiredService<ICompiledModelCodeGeneratorSelector>()
            .Select(options)
            .GenerateModel(
                context.GetService<IDesignTimeModel>()
                    .Model,
                options)
            .ToDictionary(file => file.Path, file => file.Code);
    }

    private static IModel ReadModel(
        Assembly assembly
    )
    {
        var type = assembly
            .GetTypes()
            .Single(value => typeof(IModel).IsAssignableFrom(value)
                && value.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static) is not null);

        return (IModel)type.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
    }

    private static void Configure(
        ModelBuilder model,
        bool installed,
        string mode,
        bool unused = false
    )
    {
        model
            .Entity<Node>()
            .ToTable("InstalledNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<Node>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<Edge>()
            .ToTable("InstalledEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<Edge>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<Edge>()
            .HasOne(row => row.From)
            .WithMany()
            .HasForeignKey(row => row.FromId)
            .OnDelete(DeleteBehavior.Restrict);

        model
            .Entity<Edge>()
            .HasOne(row => row.To)
            .WithMany()
            .HasForeignKey(row => row.ToId)
            .OnDelete(DeleteBehavior.Restrict);

        if (mode is not "plain")
        {
            model
                .Entity<Node>()
                .Property(row => row.Stamp)
                .HasColumnType("timestamp(6)")
                .ValueGeneratedNever();
        }

        if (mode is "nullable-timestamp")
        {
            model
                .Entity<SharedOwner>()
                .ToTable("InstalledNodes")
                .HasKey(row => row.StorageId);

            model
                .Entity<SharedOwner>()
                .Property(row => row.StorageId)
                .ValueGeneratedNever();

            model
                .Entity<SharedOwner>()
                .HasOne(row => row.Detail)
                .WithOne()
                .HasForeignKey<Node>(row => row.StorageId);

            model
                .Entity<SharedOwner>()
                .Navigation(row => row.Detail)
                .IsRequired(false);
        }

        if (unused)
        {
            model
                .Entity<UnusedNode>()
                .ToTable("UnusedInstalledNodes")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.StorageId);

            model
                .Entity<UnusedNode>()
                .Property(row => row.StorageId)
                .ValueGeneratedNever();
        }

        model.HasGraph<InstalledGraph>(graph =>
        {
            graph
                .IsDirected()
                .IsMultigraph()
                .FixedInstance(1L);

            graph.HostNodes<Node>(node =>
            {
                node.HasNodeKey(row => row.Code);

                if (mode is not "plain")
                {
                    node.HasVersion(row => row.Stamp);
                }
            });

            graph.Edges<Edge>(edge => edge
                .HasEdgeKey(row => row.StorageId)
                .HasSourceReference(row => row.From)
                .HasTargetReference(row => row.To));

            if (unused)
            {
                graph.HostNodes<UnusedNode>(node => node.HasNodeKey(row => row.Code));
            }

            if (installed)
            {
                graph.UseInstalledWorksets("IW");
            }
        });
    }

    private static void ConfigureWide(
        ModelBuilder model
    )
    {
        model
            .Entity<WideNode>()
            .ToTable("WideInstalledNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<WideNode>()
            .Property(row => row.StorageId)
            .HasMaxLength(3072)
            .HasColumnType("varbinary(3072)");

        model
            .Entity<WideEdge>()
            .ToTable("WideInstalledEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<WideEdge>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<WideEdge>()
            .HasOne(row => row.From)
            .WithMany()
            .HasForeignKey(row => row.FromId)
            .HasPrincipalKey(row => row.Code)
            .OnDelete(DeleteBehavior.Restrict);

        model
            .Entity<WideEdge>()
            .HasOne(row => row.To)
            .WithMany()
            .HasForeignKey(row => row.ToId)
            .HasPrincipalKey(row => row.Code)
            .OnDelete(DeleteBehavior.Restrict);

        model.HasGraph<WideGraph>(graph =>
        {
            graph
                .IsDirected()
                .IsMultigraph()
                .FixedInstance(1L);

            graph.HostNodes<WideNode>(node => node.HasNodeKey(row => row.Code));
            graph.Edges<WideEdge>(edge => edge
                .HasEdgeKey(row => row.Id)
                .HasSourceReference(row => row.From)
                .HasTargetReference(row => row.To));

            graph.UseInstalledWorksets("WideIW");
        });
    }

    /// <summary>Uses real principal joins without configured private proofs or literal coordinates.</summary>
    public sealed class InstalledGraph : GraphAccess<long, int, long> { }

    /// <summary>Provides physical and canonical identities plus an optional consumed timestamp role.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Node
    {
        /// <summary>Gets or sets the actual physical identity.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the nonunique canonical identity.</summary>
        public int Code { get; set; }

        /// <summary>Gets or sets the optional version role.</summary>
        public DateTime Stamp { get; set; }
    }

    /// <summary>References actual principals through their physical primary keys.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Edge
    {
        /// <summary>Gets or sets physical and named edge identity.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the physical source reference.</summary>
        public long FromId { get; set; }

        /// <summary>Gets or sets the physical target reference.</summary>
        public long ToId { get; set; }

        /// <summary>Gets or sets the source navigation.</summary>
        public Node From { get; set; } = null!;

        /// <summary>Gets or sets the target navigation.</summary>
        public Node To { get; set; } = null!;
    }

    /// <summary>Owns a real optional table-sharing principal.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SharedOwner
    {
        /// <summary>Gets or sets shared physical identity.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the optional dependent.</summary>
        public Node? Detail { get; set; }
    }

    /// <summary>Provides an unrelated declared population which needs no observed sibling.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class UnusedNode
    {
        /// <summary>Gets or sets physical identity.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets canonical identity.</summary>
        public int Code { get; set; }
    }

    /// <summary>Selects a maximal full source tuple without operation-prefix narrowing.</summary>
    public sealed class WideGraph : GraphAccess<long, int, long> { }

    /// <summary>Stores a complete 3072-byte physical key.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class WideNode
    {
        /// <summary>Gets or sets complete physical identity.</summary>
        public byte[] StorageId { get; set; } = [];

        /// <summary>Gets or sets canonical identity.</summary>
        public int Code { get; set; }
    }

    /// <summary>Uses narrow incoming keys while the observed source retains its complete wide physical key.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class WideEdge
    {
        /// <summary>Gets or sets named edge identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the narrow source lookup.</summary>
        public int FromId { get; set; }

        /// <summary>Gets or sets the narrow target lookup.</summary>
        public int ToId { get; set; }

        /// <summary>Gets or sets source navigation.</summary>
        public WideNode From { get; set; } = null!;

        /// <summary>Gets or sets target navigation.</summary>
        public WideNode To { get; set; } = null!;
    }
}
