namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Qualifies explicit index roles, private storage, and generated-model integrity.</summary>
public sealed class GraphNodeIndexMappingTests
{
    private static readonly string[] s_generationOrdinal = ["Generation", "Ordinal"];
    private static readonly string[] s_orderedLookup = ["Generation", "O0", "O1", "Ordinal"];

    /// <summary>Preserves equivalent declarations and rejects a different axis order.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GraphNodeIndexMapping_RepeatedIndexConfiguration_PreservesTheCompleteDeclaration(
        bool changeAxes
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            Configure(model, GraphNodeIndexStorage.Process);
            model.HasGraph<BasicGraph>(graph => graph.Nodes<BasicNode>(node => node.HasKdIndex(
                "spatial",
                index =>
                {
                    index
                        .UseStorage(GraphNodeIndexStorage.Process)
                        .WithVisibility(GraphNodeIndexVisibility.Fixed)
                        .Where(row => row.IsActive);

                    if (changeAxes)
                    {
                        index
                            .Axis(row => row.TenantId)
                            .Axis(row => row.Rank);
                    }
                    else
                    {
                        index
                            .Axis(row => row.Rank)
                            .Axis(row => row.TenantId);
                    }
                })));
        });

        // Act
        // WHY: Record.Exception finishes this callback before the captured context is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => context.Model);

        // Assert
        if (changeAxes)
        {
            Assert.IsType<InvalidOperationException>(failure);
        }
        else
        {
            Assert.Null(failure);
            Assert.Equal(
                2,
                GraphModelMapping.Get(context.Model, typeof(BasicGraph))
                    .NodeIndexes.Count);
        }

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Preserves coordinates, key decomposition, and membership inputs without allocating tables.</summary>
    [Theory]
    [InlineData(GraphNodeIndexVisibility.Fixed)]
    [InlineData(GraphNodeIndexVisibility.Synchronous)]
    public void Descriptor_ProcessIndexes_RetainExplicitQualifiedSourceRoles(
        GraphNodeIndexVisibility visibility
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => Configure(model, GraphNodeIndexStorage.Process, visibility));

        // Act
        var descriptor = OfflineModelFixture.Descriptor<BasicGraph>(context);
        var spatial = Assert.Single(descriptor.NodeIndexes, index => index.Kind is GraphNodeIndexKind.Kd);
        var ordered = Assert.Single(descriptor.NodeIndexes, index => index.Kind is GraphNodeIndexKind.Ordered);
        var spatialSource = Assert.Single(spatial.Sources);
        var orderedSource = Assert.Single(ordered.Sources);

        // Assert
        Assert.Equal(2, spatial.Dimensions);
        Assert.Equal(visibility, spatial.Visibility);
        Assert.Equal(typeof(CompositeSortKey), ordered.SortKeyType);
        Assert.Equal(2, orderedSource.SortKey!.Components.Count);
        Assert.All(descriptor.NodeIndexes, index => Assert.Null(index.Tables));
        Assert.Contains(spatialSource.Properties, property => property.Name == nameof(BasicNode.TenantId));
        Assert.Contains(spatialSource.Properties, property => property.Name == nameof(BasicNode.IsActive));
        if (visibility is GraphNodeIndexVisibility.Synchronous)
        {
            Assert.All(
                descriptor.NodeIndexes,
                index =>
                {
                    var owner = Assert.IsType<GraphNodeIndexRevisionOwnerDescriptor>(index.RevisionOwner);
                    Assert.Equal(
                        typeof(Guid),
                        owner
                            .Entity(context.Model)
                            .FindProperty("Revision")!.ClrType);

                    Assert.DoesNotContain(
                        owner
                            .Entity(context.Model)
                            .GetProperties(),
                        property => property.Name == "A0");
                });
        }
        else
        {
            Assert.DoesNotContain(
                context.Model.GetEntityTypes(),
                entity =>
                    entity.FindAnnotation(GraphNodeIndexModelConvention.AnnotationName)
                        ?.Value is true);
        }

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Captures typed queryable storage and narrow generation ownership without host-FK cycles.</summary>
    [Fact]
    public void Descriptor_DatabaseIndexes_HaveGenerationOwnedTypedRowsAndRetainedStorageEvidence()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => Configure(model, GraphNodeIndexStorage.Database));

        // Act
        var descriptor = OfflineModelFixture.Descriptor<BasicGraph>(context);
        var spatial = Assert.Single(descriptor.NodeIndexes, index => index.Kind is GraphNodeIndexKind.Kd);
        var tables = spatial.Tables!;
        var entities = tables
            .Entities(context.Model)
            .ToArray();

        var header = entities[0];
        var generation = entities[1];
        var rows = entities[2];
        var ordered = Assert.Single(descriptor.NodeIndexes, index => index.Kind is GraphNodeIndexKind.Ordered);
        var orderedRows = ordered.Tables!
            .Entities(context.Model)
            .Last();

        // Assert
        Assert.Equal(typeof(int), orderedRows.FindProperty("O0")!.ClrType);
        Assert.Equal(typeof(long), orderedRows.FindProperty("O1")!.ClrType);
        Assert.Contains(
            orderedRows.GetIndexes(),
            index => !index.IsUnique
                && index
                    .Properties
                    .Select(property => property.Name)
                    .SequenceEqual(
                        s_orderedLookup));

        Assert.Equal(typeof(Guid), header.FindProperty("G0")!.ClrType);
        Assert.Equal(typeof(long), rows.FindProperty("K0")!.ClrType);
        Assert.Equal(typeof(double), rows.FindProperty("A0")!.ClrType);
        Assert.Equal(typeof(double), rows.FindProperty("A1")!.ClrType);
        Assert.Equal(typeof(long), rows.FindProperty("NodeRank")!.ClrType);
        Assert.Equal(s_generationOrdinal, rows.FindPrimaryKey()!.Properties.Select(property => property.Name));
        Assert.Same(
            generation,
            Assert.Single(rows.GetForeignKeys())
                .PrincipalEntityType);

        Assert.Same(
            header,
            Assert.Single(generation.GetForeignKeys())
                .PrincipalEntityType);

        Assert.Empty(header.GetForeignKeys());
        Assert.NotNull(descriptor.StorageShape);
        Assert.Contains(rows.Name, descriptor.StorageShape.Document, StringComparison.Ordinal);
        Assert.Contains(descriptor.StorageChecks, checks => checks.EntityName == rows.Name);
        Assert.Contains(rows.FindProperty("A0")!, GraphModelFactSelection.SelectedProperties(descriptor));
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>A synchronous owner cannot be erased or rebound through manifest-controlled entity names.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Read_SynchronousRevisionOwner_CannotBeDroppedOrSubstituted(
        bool substitute
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();

        // WHY: A captured configuration gives each adversarial case its own cached model before annotation mutation.
        // ReSharper disable once ConvertToConstant.Local
        var storage = GraphNodeIndexStorage.Process;
        using var context = fixture.Create(model => Configure(model, storage, GraphNodeIndexVisibility.Synchronous));
        var runtime = (RuntimeModel)context.Model;
        var document = JsonNode.Parse((string)runtime.FindAnnotation(GraphManifest.AnnotationName)!.Value!)!;
        var index = document[1]![0]![18]![0]!;

        if (substitute)
        {
            index[10]![0] = "Doka:Graph:NodeIndex:foreign:Header";
        }
        else
        {
            index[10] = null;
        }

        runtime.SetAnnotation(GraphManifest.AnnotationName, document.ToJsonString());

        // Act
        var failure = Record.Exception(() => GraphCompiledModelBindings.Read(runtime, typeof(BasicGraph)));

        // Assert
        var error = Assert.IsType<GraphMappingException>(failure);
        Assert.Equal(GraphMappingFailureReason.InvalidManifest, error.Reason);
        Assert.Contains("freshness owner", error.Message, StringComparison.Ordinal);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Rejects incomplete role declarations before any index operation can execute.</summary>
    [Theory]
    [InlineData("storage")]
    [InlineData("visibility")]
    [InlineData("axes")]
    [InlineData("key")]
    [InlineData("process-tables")]
    public void GraphNodeIndexMapping_IncompleteIndexContracts_FailDuringMapping(
        string missing
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureBasic(model);
            model.HasGraph<BasicGraph>(graph => graph.Nodes<BasicNode>(node =>
            {
                if (missing is "key")
                {
                    node.HasOrderedIndex<long>(
                        "invalid",
                        index => index
                            .UseStorage(GraphNodeIndexStorage.Process)
                            .WithVisibility(GraphNodeIndexVisibility.Fixed));

                    return;
                }

                node.HasKdIndex(
                    "invalid",
                    index =>
                    {
                        if (missing is not "storage")
                        {
                            index.UseStorage(GraphNodeIndexStorage.Process);
                        }

                        if (missing is not "visibility")
                        {
                            index.WithVisibility(GraphNodeIndexVisibility.Fixed);
                        }

                        if (missing is not "axes")
                        {
                            index.Axis(row => row.Rank);
                        }

                        if (missing is "process-tables")
                        {
                            index.ToTables("InvalidIndex", null);
                        }
                    });
            }));
        });

        // Act
        // WHY: Record.Exception finishes this callback before the captured context is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => context.Model);

        // Assert
        Assert.IsType<GraphMappingException>(failure);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Preserves actual sort-key type authority and native storage through real generated C# models.</summary>
    [Theory]
    [InlineData(GraphNodeIndexStorage.Process, GraphNodeIndexVisibility.Fixed)]
    [InlineData(GraphNodeIndexStorage.Database, GraphNodeIndexVisibility.Fixed)]
    [InlineData(GraphNodeIndexStorage.Process, GraphNodeIndexVisibility.Synchronous)]
    [InlineData(GraphNodeIndexStorage.Database, GraphNodeIndexVisibility.Synchronous)]
    public async Task CompileAsync_GeneratedModels_RetainIndexContractsAndCompositeSortKeys(
        GraphNodeIndexStorage storage,
        GraphNodeIndexVisibility visibility
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var ordinary = fixture.Create(model => Configure(model, storage, visibility));
        await using var services = GraphModelParityTests.DesignServices(ordinary);
        using var compiler = new GraphCompilerDriver();
        var expected = OfflineModelFixture.Descriptor<BasicGraph>(ordinary);
        var files = Generate(ordinary, services);

        // Act
        var compilation = await compiler.CompileAsync(
            files,
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        await using var restored = fixture.Create(model: ReadModel(compilation.Load()));
        var actual = OfflineModelFixture.Descriptor<BasicGraph>(restored);
        var ordered = Assert.Single(actual.NodeIndexes, index => index.Kind is GraphNodeIndexKind.Ordered);

        // Assert
        Assert.True(compilation.ExitCode == 0, compilation.Output);
        Assert.Equal(expected.NodeIndexes.Select(index => index.Name), actual.NodeIndexes.Select(index => index.Name));
        Assert.Equal(typeof(CompositeSortKey), ordered.SortKeyType);
        Assert.Equal(expected.StorageShape, actual.StorageShape);
        Assert.All(
            ordered.Sources[0].SortKey!.Properties,
            property =>
                Assert.Same(restored.Model, property.Metadata.DeclaringType.Model));

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Round-trips migration snapshots with private index schema and known key types.</summary>
    [Theory]
    [InlineData(GraphNodeIndexStorage.Process, GraphNodeIndexVisibility.Fixed)]
    [InlineData(GraphNodeIndexStorage.Database, GraphNodeIndexVisibility.Fixed)]
    [InlineData(GraphNodeIndexStorage.Process, GraphNodeIndexVisibility.Synchronous)]
    [InlineData(GraphNodeIndexStorage.Database, GraphNodeIndexVisibility.Synchronous)]
    public async Task CompileAsync_MigrationSnapshots_RetainIndexSchemaAndManifest(
        GraphNodeIndexStorage storage,
        GraphNodeIndexVisibility visibility
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var context = fixture.Create(model => Configure(model, storage, visibility));
        await using var services = GraphModelParityTests.DesignServices(context);
        using var compiler = new GraphCompilerDriver();
        var design = context.GetService<IDesignTimeModel>()
            .Model;

        var source = services
            .GetRequiredService<IMigrationsCodeGeneratorSelector>()
            .Select("C#")
            .GenerateSnapshot("GraphAcceptance.NodeIndexes", typeof(MappingContext), "IndexSnapshot", design);

        // Act
        var result = await compiler.CompileAsync(
            new Dictionary<string, string> { ["Snapshot.cs"] = source },
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var snapshot = (ModelSnapshot)Activator.CreateInstance(
            result
                .Load()
                .GetType("GraphAcceptance.NodeIndexes.IndexSnapshot")!,
            nonPublic: true)!;

        var restored = context
            .GetService<IModelRuntimeInitializer>()
            .Initialize(snapshot.Model, designTime: true);

        var differences = context
            .GetService<IMigrationsModelDiffer>()
            .GetDifferences(design.GetRelationalModel(), restored.GetRelationalModel());

        var keyTypes = restored
            .GetAnnotations()
            .Where(annotation => annotation.Name.StartsWith(
                GraphNodeIndexModelAnnotations.TypePrefix,
                StringComparison.Ordinal))
            .Select(annotation => annotation.Value)
            .ToArray();

        // Assert
        Assert.True(result.ExitCode == 0, result.Output);
        Assert.Empty(differences);
        Assert.Equal(typeof(CompositeSortKey), Assert.Single(keyTypes));
        Assert.Equal(
            design.FindAnnotation(GraphNodeIndexModelAnnotations.InventoryName(0))!.Value,
            restored.FindAnnotation(GraphNodeIndexModelAnnotations.InventoryName(0))!.Value);

        Assert.Equal(
            design.FindAnnotation(GraphManifest.AnnotationName)!.Value,
            restored.FindAnnotation(GraphManifest.AnnotationName)!.Value);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Rejects removal of the complete index record even when ordinary graph metadata remains valid.</summary>
    [Fact]
    public async Task CompileAsync_DroppedGeneratedIndexInventory_FailsClosed()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var ordinary = fixture.Create(model => Configure(model, GraphNodeIndexStorage.Process));
        await using var services = GraphModelParityTests.DesignServices(ordinary);
        using var compiler = new GraphCompilerDriver();
        var files = Generate(ordinary, services);
        var manifest = (string)ordinary
            .GetService<IDesignTimeModel>()
            .Model
            .FindAnnotation(GraphManifest.AnnotationName)!.Value!;

        var document = JsonNode.Parse(manifest)!;
        document[1]![0]!
            .AsArray()
            .RemoveAt(18);

        var helper = services.GetRequiredService<ICSharpHelper>();
        var before = helper.Literal(manifest);
        var after = helper.Literal(document.ToJsonString());
        var altered = files.ToDictionary(
            pair => pair.Key,
            pair => pair.Value.Replace(before, after, StringComparison.Ordinal));

        // Act
        var compilation = await compiler.CompileAsync(
            altered,
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        await using var restored = fixture.Create(model: ReadModel(compilation.Load()));

        // WHY: Record.Exception finishes this callback before the captured context is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(restored.Graph<BasicGraph>);

        // Assert
        Assert.True(compilation.ExitCode == 0, compilation.Output);
        var error = Assert.IsType<GraphMappingException>(failure);
        Assert.Equal(GraphMappingFailureReason.InvalidManifest, error.Reason);
        Assert.Contains("lost its complete index records", error.Message, StringComparison.Ordinal);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Creates an ordinary model with both optional index families and real existing scalar sources.</summary>
    internal static void Configure(
        ModelBuilder model,
        GraphNodeIndexStorage storage,
        GraphNodeIndexVisibility visibility = GraphNodeIndexVisibility.Fixed
    )
    {
        MappingDefinitions.ConfigureBasic(model);
        var shape = GraphKey.Components(
            (CompositeSortKey key) => new
            {
                key.Rank,
                key.Tenant,
            },
            parts => new CompositeSortKey(parts.Rank, parts.Tenant));

        model.HasGraph<BasicGraph>(graph => graph.Nodes<BasicNode>(node => node
            .HasKdIndex(
                "spatial",
                index => index
                    .UseStorage(storage)
                    .WithVisibility(visibility)
                    .Axis(row => row.Rank)
                    .Axis(row => row.TenantId)
                    .Where(row => row.IsActive))
            .HasOrderedIndex<CompositeSortKey>(
                "ordered",
                index => index
                    .UseStorage(storage)
                    .WithVisibility(visibility)
                    .Key(
                        shape,
                        row => new
                        {
                            row.Rank,
                            Tenant = row.TenantId,
                        }))));
    }

    private static Dictionary<string, string> Generate(
        MappingContext context,
        ServiceProvider services
    )
    {
        var options = new CompiledModelCodeGenerationOptions
        {
            ContextType = typeof(MappingContext),
            ModelNamespace = "GraphAcceptance.NodeIndexes",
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
            .Single(candidate => typeof(IModel).IsAssignableFrom(candidate)
                && candidate.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static) is not null);

        return (IModel)type.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
    }

    /// <summary>Supplies a custom sort-key type not otherwise reachable from the GraphAccess key domain.</summary>
    public readonly record struct CompositeSortKey
    {
        /// <summary>Creates the explicitly composed sort key.</summary>
        public CompositeSortKey(
            int rank,
            long tenant
        )
        {
            Rank = rank;
            Tenant = tenant;
        }

        /// <summary>Gets the first ordered component.</summary>
        public int Rank { get; }

        /// <summary>Gets the second ordered component.</summary>
        public long Tenant { get; }
    }
}
