namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphCompiledModelTests
{
    [Theory]
    [InlineData(GraphKind.Directed)]
    [InlineData(GraphKind.Undirected)]
    [InlineData(GraphKind.Mixed)]
    public async Task GenerateModel_NativeCompiledSimpleOwnerBindings_PreserveRootAndNestedKindPaths(
        GraphKind kind
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var ordinary = fixture.Create(model => MappingDefinitions.ConfigureSimpleOwners(model, kind));
        await using var services = GraphModelParityTests.DesignServices(ordinary);
        using var compiler = new GraphCompilerDriver();
        var options = new CompiledModelCodeGenerationOptions
        {
            ContextType = typeof(MappingContext),
            ModelNamespace = "GraphAcceptance.OwnerKinds",
            Language = "C#",
            UseNullableReferenceTypes = true,
        };

        // Act
        var generated = services
            .GetRequiredService<ICompiledModelCodeGeneratorSelector>()
            .Select(options)
            .GenerateModel(
                ordinary.GetService<IDesignTimeModel>()
                    .Model,
                options);

        var result = await compiler.CompileAsync(
            generated.ToDictionary(file => file.Path, file => file.Code),
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var assembly = result.Load();
        var modelType = assembly
            .GetTypes()
            .Single(type => typeof(IModel).IsAssignableFrom(type)
                && type.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static) is not null);

        var model = (IModel)modelType
            .GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)!
            .GetValue(null)!;

        await using var compiled = fixture.Create(model: model);
        var accessType = kind switch
        {
            GraphKind.Directed => typeof(OwnerDirectedGraph),
            GraphKind.Undirected => typeof(OwnerUndirectedGraph),
            _ => typeof(OwnerMixedGraph),
        };

        _ = kind switch
        {
            GraphKind.Directed => (object)compiled.Graph<OwnerDirectedGraph>(),
            GraphKind.Undirected => compiled.Graph<OwnerUndirectedGraph>(),
            _ => compiled.Graph<OwnerMixedGraph>(),
        };

        var descriptor = GraphModelMapping.Get(compiled.Model, accessType);
        var key = OfflineModelFixture
            .Source<OwnerWindow>(descriptor)
            .Roles
            .Single(role =>
                role.Kind == GraphRoleKind.WindowEdgeOwner)
            .KeyBinding!;

        var direction = kind == GraphKind.Undirected
            ? EdgeKind.Undirected
            : EdgeKind.Directed;

        var value = ((Func<OwnerWindow, SimpleEdgeKey<ResourceKey>>)key.Read!.Compile())(
            new OwnerWindow
            {
                Kind = 7,
                FromLocalId = 11,
                TargetKind = 9,
                ToLocalId = 13,
                Direction = direction,
            });

        // Assert
        Assert.True(result.ExitCode == 0, result.Output);
        Assert.Equal(
            s_namesFirstKindSecondLocalIdKindFirstLocalIdSecondKind,
            key.CanonicalPaths.Select(path => string.Join(".", path)));

        Assert.Equal(direction, value.Kind);
        Assert.Equal(new ResourceKey(7, 11), value.First);
        Assert.Equal(new ResourceKey(9, 13), value.Second);
        Assert.Equal(
            GraphModelParityTests.Facts(GraphModelMapping.Get(ordinary.Model, accessType)),
            GraphModelParityTests.Facts(descriptor));

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public async Task GenerateModel_NativeCompiled_JoinBindingsPreservePublicGuidReadsAndNativeStorageTuples()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var ordinary = fixture.Create(MappingDefinitions.ConfigureJoinedEndpoints);
        await using var services = GraphModelParityTests.DesignServices(ordinary);
        using var compiler = new GraphCompilerDriver();
        var options = new CompiledModelCodeGenerationOptions
        {
            ContextType = typeof(MappingContext),
            ModelNamespace = "GraphAcceptance.Joined",
            Language = "C#",
            UseNullableReferenceTypes = true,
        };

        // Act
        var generated = services
            .GetRequiredService<ICompiledModelCodeGeneratorSelector>()
            .Select(options)
            .GenerateModel(
                ordinary.GetService<IDesignTimeModel>()
                    .Model,
                options);

        var result = await compiler.CompileAsync(
            generated.ToDictionary(file => file.Path, file => file.Code),
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var assembly = result.Load();
        var generatedModel = assembly
            .GetTypes()
            .Single(type => typeof(IModel).IsAssignableFrom(type)
                && type.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static) is not null);

        var model = (IModel)generatedModel
            .GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)!
            .GetValue(null)!;

        await using var compiled = fixture.Create(model: model);
        var key = new ScopeKey(Guid.NewGuid(), Guid.NewGuid());
        var simpleReference = compiled
            .Graph<JoinedSimpleGraph>()
            .InGraph(key)
            .Reference;

        var multiReference = compiled
            .Graph<JoinedMultiGraph>()
            .InGraph(key)
            .Reference;

        var accessTypes = new[] { typeof(JoinedSimpleGraph), typeof(JoinedMultiGraph) };
        var expected = Guid.NewGuid();
        var row = new JoinedEdge
        {
            FromStorageId = 91,
            Source = new JoinedNode
            {
                StorageId = 91,
                PublicId = expected,
            },
        };

        // Assert
        Assert.True(result.ExitCode == 0, result.Output);
        Assert.Equal(key, simpleReference.Key);
        Assert.Equal(key, multiReference.Key);
        Assert.All(
            accessTypes,
            type =>
            {
                var descriptor = GraphModelMapping.Get(compiled.Model, type);
                var source = OfflineModelFixture.Source<JoinedEdge>(descriptor)
                    .SourceKey!;

                Assert.Equal(
                    GraphModelParityTests.Facts(GraphModelMapping.Get(ordinary.Model, type)),
                    GraphModelParityTests.Facts(descriptor));

                Assert.Equal(GraphEndpointBindingKind.PrincipalJoin, source.BindingKind);
                Assert.Equal(s_namesFromStorageId, source.DependentForeignKey.Select(property => property.Name));
                Assert.Equal(s_namesStorageId, source.PrincipalKey.Select(property => property.Name));
                Assert.Equal(s_namesPublicId, source.CanonicalPrincipalKey.Select(property => property.Name));
                Assert.Equal(expected, ((Func<JoinedEdge, Guid>)source.Read!.Compile())(row));
            });

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public async Task GenerateModel_NativeDokaGeneratedModel_CompilesAndUseModelPreservesAllSixGraphDefinitions()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var ordinary = fixture.Create();
        await using var services = GraphModelParityTests.DesignServices(ordinary);
        using var compiler = new GraphCompilerDriver();
        var design = ordinary.GetService<IDesignTimeModel>()
            .Model;

        var options = new CompiledModelCodeGenerationOptions
        {
            ContextType = typeof(MappingContext),
            ModelNamespace = "GraphAcceptance.Compiled",
            Language = "C#",
            UseNullableReferenceTypes = true,
        };

        var generator = services
            .GetRequiredService<ICompiledModelCodeGeneratorSelector>()
            .Select(options);

        // Act
        var generated = generator.GenerateModel(design, options);
        var result = await compiler.CompileAsync(
            generated.ToDictionary(file => file.Path, file => file.Code),
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var assembly = result.Load();
        var generatedModel = assembly
            .GetTypes()
            .Single(type => typeof(IModel).IsAssignableFrom(type)
                && type.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static) is not null);

        var model = (IModel)generatedModel
            .GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)!
            .GetValue(null)!;

        await using var compiled = fixture.Create(model: model);

        // WHY: Creating each typed reference is the act under test; the assertion only counts them.
        // ReSharper disable once CollectionNeverQueried.Local
        object[] references =
        [
            compiled
                .Graph<FamilyGraph>()
                .InGraph(new FamilyId(Guid.Empty))
                .Reference,
            compiled
                .Graph<ScimGraph>()
                .InGraph(new ScopeKey(Guid.Empty, Guid.Empty))
                .Reference,
            compiled
                .Graph<RouteGraph>()
                .InGraph(Guid.Empty)
                .Reference,
            compiled
                .Graph<MixedGraph>()
                .InGraph(Guid.Empty)
                .Reference,
            compiled
                .Graph<ShadowGraph>()
                .InGraph(Guid.Empty)
                .Reference,
            compiled
                .Graph<FixedGraph>()
                .InGraph(new FamilyId(Guid.Empty))
                .Reference,
        ];

        var accessTypes = new[]
        {
            typeof(FamilyGraph),
            typeof(ScimGraph),
            typeof(RouteGraph),
            typeof(MixedGraph),
            typeof(ShadowGraph),
            typeof(FixedGraph),
        };

        // Assert
        Assert.True(result.ExitCode == 0, result.Output);
        Assert.Equal(6, references.Length);
        Assert.Same(model, compiled.Model);
        Assert.Contains(generated, file => file.Code.Contains("Doka:Graph:Manifest", StringComparison.Ordinal));
        Assert.All(
            accessTypes,
            type => Assert.Equal(
                GraphModelParityTests.Facts(GraphModelMapping.Get(ordinary.Model, type)),
                GraphModelParityTests.Facts(GraphModelMapping.Get(compiled.Model, type))));

        var scim = GraphModelMapping.Get(compiled.Model, typeof(ScimGraph));
        var instance = OfflineModelFixture.Source<SourceScope>(scim);
        var predicate = (Expression<Func<SourceScope, bool>>)instance.Roles
            .Single(role => role.Kind == GraphRoleKind.SourceFilter)
            .Expression!;

        Assert.True(
            predicate
                .Compile()(new SourceScope { IsActive = true }));

        Assert.False(
            predicate
                .Compile()(new SourceScope { IsActive = false }));

        Assert.NotNull(instance.GraphKey!.Compose);
        Assert.NotNull(instance.GraphKey.Split);
        Assert.IsType<MembershipIdConverter>(
            compiled.Model
                .FindEntityType(typeof(MembershipRow))!
                .FindProperty("Id")!
                .GetTypeMapping()
                .Converter);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void GenerateModel_Host_FilterProfileIsExplicitlySeparateFromEf10CompiledProfile()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var ordinary = fixture.Create(MappingDefinitions.ConfigureBasic, hostFilters: true);
        using var services = GraphModelParityTests.DesignServices(ordinary);
        var options = new CompiledModelCodeGenerationOptions
        {
            ContextType = typeof(MappingContext),
            ModelNamespace = "GraphAcceptance.HostFiltered",
            Language = "C#",
        };

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the owning using scope ends.
        // ReSharper disable once AccessToDisposedClosure
        var capturedError = Record.Exception(() => services
            .GetRequiredService<ICompiledModelCodeGeneratorSelector>()
            .Select(options)
            .GenerateModel(

                // WHY: Record.Exception invokes this callback synchronously before the owning using scope ends.
                // ReSharper disable once AccessToDisposedClosure
                ordinary.GetService<IDesignTimeModel>()
                    .Model,
                options));

        // Assert
        var error = Assert.IsType<InvalidOperationException>(capturedError);

        Assert.Contains("query filter", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.NotNull(ordinary.Graph<BasicGraph>());
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
