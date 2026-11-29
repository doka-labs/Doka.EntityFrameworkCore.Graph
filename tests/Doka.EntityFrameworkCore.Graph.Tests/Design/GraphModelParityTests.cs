namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed class GraphModelParityTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task CompileAsync_LiteralAdjacencySnapshot_PreservesFullSchemaAndPrimitiveShape(
        bool compactNodes,
        bool compactOriginals
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var context = fixture.Create(model => GraphLiteralKeyComponentTests.Configure(
            model,
            adjacency: true,
            compactNodes: compactNodes,
            compactOriginals: compactOriginals));

        await using var services = DesignServices(context);
        using var compiler = new GraphCompilerDriver();
        var design = context.GetService<IDesignTimeModel>()
            .Model;

        var ordinary = GraphModelMapping.Get(context.Model, typeof(GraphLiteralKeyComponentTests.LiteralGraph));
        var source = services
            .GetRequiredService<IMigrationsCodeGeneratorSelector>()
            .Select("C#")
            .GenerateSnapshot("GraphAcceptance.Adjacency", typeof(MappingContext), "AdjacencySnapshot", design);

        // Act
        var result = await compiler.CompileAsync(
            new Dictionary<string, string> { ["Snapshot.cs"] = source },
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var snapshot = (ModelSnapshot)Activator.CreateInstance(
            result
                .Load()
                .GetType("GraphAcceptance.Adjacency.AdjacencySnapshot")!,
            nonPublic: true)!;

        var restored = context
            .GetService<IModelRuntimeInitializer>()
            .Initialize(snapshot.Model, designTime: true);

        var differences = context
            .GetService<IMigrationsModelDiffer>()
            .GetDifferences(design.GetRelationalModel(), restored.GetRelationalModel());

        var designBinding = GraphModelMapping.Get(design, typeof(GraphLiteralKeyComponentTests.LiteralGraph));

        // Assert
        Assert.True(result.ExitCode == 0, result.Output);
        Assert.Empty(differences);
        Assert.Equal(
            design.FindAnnotation(GraphManifest.AnnotationName)!.Value,
            restored.FindAnnotation(GraphManifest.AnnotationName)!.Value);

        Assert.Equal(Facts(ordinary), Facts(designBinding));
        Assert.Equal(ordinary.StorageShape, designBinding.StorageShape);
        Assert.Equal(NativeFacets(design), NativeFacets(restored));
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void GetService_RuntimeAndDesignModels_PublishTheSamePrimitiveManifestAndReboundRoles()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create();

        // Act
        var runtime = context.Model;
        var design = context.GetService<IDesignTimeModel>()
            .Model;

        var runtimeGraph = GraphModelMapping.Get(runtime, typeof(ScimGraph));
        var designGraph = GraphModelMapping.Get(design, typeof(ScimGraph));
        var manifest = runtime.FindAnnotation("Doka:Graph:Manifest")!.Value;

        // Assert
        Assert.IsType<string>(manifest);
        Assert.Equal(manifest, design.FindAnnotation("Doka:Graph:Manifest")!.Value);
        Assert.Equal(Facts(runtimeGraph), Facts(designGraph));
        Assert.All(
            runtimeGraph.Sources,
            source => Assert.Same(
                runtime.FindEntityType(source.Metadata.Name),
                source.Metadata));

        Assert.All(
            designGraph.Sources,
            source => Assert.Same(
                design.FindEntityType(source.Metadata.Name),
                source.Metadata));

        Assert.Null(runtime.FindAnnotation("Doka:Graph:Declarations"));
        Assert.Null(design.FindAnnotation("Doka:Graph:Declarations"));
        Assert.DoesNotContain(
            runtime.GetAnnotations(),
            annotation => annotation.Value is DbContext
                or GraphModelDescriptor
                or GraphDefinitionDeclaration
                or Delegate);
    }

    [Fact]
    public async Task GenerateSnapshot_ActualNativeSnapshotGeneration_CompilesAndPreservesRelationalAndGraphMetadata()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var context = fixture.Create();
        await using var services = DesignServices(context);
        using var compiler = new GraphCompilerDriver();
        var design = context.GetService<IDesignTimeModel>()
            .Model;

        var generator = services
            .GetRequiredService<IMigrationsCodeGeneratorSelector>()
            .Select("C#");

        // Act
        var source = generator.GenerateSnapshot(
            "GraphAcceptance.Generated",
            typeof(MappingContext),
            "AcceptanceSnapshot",
            design);

        var result = await compiler.CompileAsync(
            new Dictionary<string, string> { ["Snapshot.cs"] = source },
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var assembly = result.Load();
        var snapshotType = assembly.GetType("GraphAcceptance.Generated.AcceptanceSnapshot")!;
        var snapshot = (ModelSnapshot)Activator.CreateInstance(snapshotType, nonPublic: true)!;
        var restored = context
            .GetService<IModelRuntimeInitializer>()
            .Initialize(snapshot.Model, designTime: true);

        var differ = context.GetService<IMigrationsModelDiffer>();
        var differences = differ.GetDifferences(design.GetRelationalModel(), restored.GetRelationalModel());
        var unsupportedError = Record.Exception(() => GraphCompiledModelBindings.Read(restored, typeof(RouteGraph)));

        // Assert
        Assert.True(result.ExitCode == 0, result.Output);
        Assert.Empty(differences);
        Assert.Contains("Doka:Graph:Manifest", source, StringComparison.Ordinal);
        Assert.Contains("UseStorageEngine(", source, StringComparison.Ordinal);
        Assert.Contains("\"InnoDB\"", source, StringComparison.Ordinal);
        Assert.Equal(
            design.FindAnnotation("Doka:Graph:Manifest")!.Value,
            restored.FindAnnotation("Doka:Graph:Manifest")!.Value);

        Assert.NotEmpty(NativeFacets(design));
        Assert.Equal(NativeFacets(design), NativeFacets(restored));
        var unsupported = Assert.IsType<GraphMappingException>(unsupportedError);
        Assert.Equal(GraphMappingFailureReason.InvalidManifest, unsupported.Reason);
        Assert.Contains("known type", unsupported.Message, StringComparison.Ordinal);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    internal static ServiceProvider DesignServices(
        DbContext context
    )
    {
        var services = new ServiceCollection();
        services.AddEntityFrameworkDesignTimeServices();
        services.AddDbContextDesignTimeServices(context);
        new MySqlDesignTimeServices()
            .ConfigureDesignTimeServices(services);

        return services.BuildServiceProvider();
    }

    internal static string[] Facts(
        GraphModelDescriptor descriptor
    ) => descriptor
        .Sources
        .OrderBy(source => source.Path, StringComparer.Ordinal)
        .SelectMany(source => new[]
        {
            "source:" + source.Path + ":" + source.Kind + ":" + source.GraphOwned + ":" + source.OwnerPath,
            "graph:"
            + source.GraphKey?.CanonicalType
            + ":"
            + string.Join(",", source.GraphKey?.Properties.Select(property => property.Name) ?? []),
            "key:"
            + source.Key?.CanonicalType
            + ":"
            + string.Join(",", source.Key?.Properties.Select(property => property.Name) ?? []),
            "from:" + string.Join(",", source.SourceKey?.Properties.Select(property => property.Name) ?? []),
            "to:" + string.Join(",", source.TargetKey?.Properties.Select(property => property.Name) ?? []),
            "from-binding:"
            + source.SourceKey?.BindingKind
            + ":"
            + string.Join(",", source.SourceKey?.DependentForeignKey.Select(property => property.Name) ?? [])
            + ":"
            + string.Join(",", source.SourceKey?.PrincipalKey.Select(property => property.Name) ?? [])
            + ":"
            + string.Join(",", source.SourceKey?.CanonicalPrincipalKey.Select(property => property.Name) ?? []),
            "to-binding:"
            + source.TargetKey?.BindingKind
            + ":"
            + string.Join(",", source.TargetKey?.DependentForeignKey.Select(property => property.Name) ?? [])
            + ":"
            + string.Join(",", source.TargetKey?.PrincipalKey.Select(property => property.Name) ?? [])
            + ":"
            + string.Join(",", source.TargetKey?.CanonicalPrincipalKey.Select(property => property.Name) ?? []),
        }.Concat(
            source.Roles.Select(role => "role:"
                + role.Kind
                + ":"
                + role.Name
                + ":"
                + role.ValueType
                + ":"
                + role.Flags
                + ":"
                + string.Join(",", role.Properties.Select(property => property.Name))
                + ":"
                + role.RelatedSource
                + ":"
                + role.Constant?.ValueType
                + ":"
                + role.Constant?.Value)))
        .Concat(
            descriptor.Sources.SelectMany(source =>
                new[] { source.GraphKey, source.Key, source.SourceKey, source.TargetKey }
                    .OfType<GraphKeyDescriptor>()
                    .SelectMany(key => key.Components.Select(component =>
                        "component:"
                        + source.Path
                        + ":"
                        + component.Index
                        + ":"
                        + string.Join(".", component.Path)
                        + ":"
                        + component.ClrType
                        + ":"
                        + component.Property?.EntityName
                        + ":"
                        + component.Property?.Name
                        + ":"
                        + component.Literal?.ValueType
                        + ":"
                        + component.Literal?.Value))))
        .Concat(
            descriptor.Adjacency?.Tables.Select(table => "adjacency:"
                + table.Role
                + ":"
                + table.Schema
                + ":"
                + table.TableName
                + ":"
                + table.EntityName)
            ?? [])
        .Append(
            "shape:"
            + descriptor.StorageShape?.Format
            + ":"
            + descriptor.StorageShape?.DigestHex
            + ":"
            + descriptor.StorageShape?.Document)
        .Prepend(
            "definition:"
            + descriptor.Identity
            + ":"
            + descriptor.Kind
            + ":"
            + descriptor.IsMultigraph
            + ":"
            + descriptor.AllowSelfEdges
            + ":"
            + descriptor.GraphKeyType
            + ":"
            + descriptor.NodeKeyType
            + ":"
            + descriptor.EdgeKeyType)

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    private static string[] NativeFacets(
        IModel model
    ) => model
        .GetEntityTypes()
        .SelectMany(entity =>
            entity
                .GetAnnotations()
                .Where(annotation => annotation.Name.StartsWith("Doka:MySql:", StringComparison.Ordinal))
                .Select(annotation => entity.Name + ":" + annotation.Name + ":" + NativeValue(annotation.Value))
                .Concat(
                    entity
                        .GetProperties()
                        .SelectMany(property => property
                            .GetAnnotations()
                            .Where(annotation => annotation.Name.StartsWith("Doka:MySql:", StringComparison.Ordinal))
                            .Select(annotation => entity.Name
                                + ":"
                                + property.Name
                                + ":"
                                + annotation.Name
                                + ":"
                                + NativeValue(annotation.Value))))
                .Concat(
                    entity
                        .GetIndexes()
                        .SelectMany(index => index
                            .GetAnnotations()
                            .Where(annotation => annotation.Name.StartsWith("Doka:MySql:", StringComparison.Ordinal))
                            .Select(annotation => entity.Name
                                + ":"
                                + index.GetDatabaseName()
                                + ":"
                                + annotation.Name
                                + ":"
                                + NativeValue(annotation.Value)))))
        .Order(StringComparer.Ordinal)

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    private static string NativeValue(
        object? value
    ) => value is Array array
        ? string.Join(",", array.Cast<object?>())
        : value?.ToString() ?? "null";
}
