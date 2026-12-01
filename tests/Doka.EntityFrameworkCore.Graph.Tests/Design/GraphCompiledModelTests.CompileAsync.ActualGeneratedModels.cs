namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphCompiledModelTests
{
    /// <summary>Preserves the actual generated broad installed owner and sequence identities.</summary>
    /// <param name="broadScope">Whether graph scope also requires the operation-only physical owner.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CompileAsync_ActualGeneratedModels_PreserveBroadInstalledSequenceIdentities(
        bool broadScope
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var ordinary = fixture.Create(model =>
        {
            var scopes = model
                .Entity<BroadStorageScope>()
                .ToTable("CompiledBroadScopes");

            scopes.HasKey(row => row.Id);
            scopes
                .Property(row => row.Id)
                .ValueGeneratedNever();

            scopes
                .Property(row => row.Key)
                .IsRequired()
                .HasColumnType(
                    broadScope
                        ? "longtext"
                        : "varchar(32)");

            var nodes = model
                .Entity<BroadStorageNode>()
                .ToTable("CompiledBroadNodes");

            nodes.HasKey(row => row.Id);
            nodes
                .Property(row => row.Id)
                .ValueGeneratedNever();

            nodes
                .Property(row => row.Scope)
                .IsRequired()
                .HasColumnType(
                    broadScope
                        ? "longtext"
                        : "varchar(32)");

            nodes
                .Property(row => row.Key)
                .IsRequired()
                .HasColumnType("longtext");

            model.HasGraph<BroadStorageGraph>(graph =>
            {
                graph
                    .HasIdentity("compiled.broad-storage")
                    .IsDirected()
                    .UseInstalledWorksets("CompiledBroad");

                graph.Instances<BroadStorageScope>(scope => scope
                    .HasGraphKey(row => row.Key)
                    .WhereSource(row => row.Id > 0));

                graph.Nodes<BroadStorageNode>(node => node
                    .HasGraphKey(row => row.Scope)
                    .HasNodeKey(row => row.Key)
                    .WhereSource(row => row.Id > 0));
            });
        });

        await using var services = GraphModelParityTests.DesignServices(ordinary);
        using var compiler = new GraphCompilerDriver();
        var options = new CompiledModelCodeGenerationOptions
        {
            ContextType = typeof(MappingContext),
            ModelNamespace = "GraphAcceptance.BroadWorksets",
            Language = "C#",
            UseNullableReferenceTypes = true,
        };

        var design = ordinary.GetService<IDesignTimeModel>()
            .Model;

        var generated = services
            .GetRequiredService<ICompiledModelCodeGeneratorSelector>()
            .Select(options)
            .GenerateModel(design, options);

        var before = OfflineModelFixture.Descriptor<BroadStorageGraph>(ordinary);
        var files = generated.ToDictionary(file => file.Path, file => file.Code);

        // Act
        var result = await compiler.CompileAsync(
            files,
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var changedResult = await compiler.CompileAsync(
            files,
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        await using var restored = fixture.Create(model: ReadGeneratedModel(result.Load()));
        await using var changed = fixture.Create(model: ReadGeneratedModel(changedResult.Load()));
        var after = OfflineModelFixture.Descriptor<BroadStorageGraph>(restored);
        var owner = after.Workset.Model.FindEntityType(after.Workset.OwnerEntityName)!;
        var current = after.Workset.Model.FindEntityType(after.Workset.CurrentEntityName)!;
        var resultRow = after.Workset.InstalledResultEntities.First();

        // WHY: Change the real initialized generated metadata before Graph publishes a binding.
        // The unchanged manifest must reject a retargeted live workspace key, not just a new digest.
        var changedModel = changed.Model;
        var changedRow = (RuntimeEntityType)changedModel.FindEntityType(after.Workset.CurrentEntityName)!;
        var changedIdentity = owner.FindPrimaryKey()!
            .Properties
            .Select(property => property.Name)
            .Append("K0")
            .Select(name => changedRow.FindProperty(name)!)
            .ToArray();

        var changedKey = changedRow.AddKey(changedIdentity);
        changedRow.SetPrimaryKey(changedKey);
        BroadStorageGraph? published = null;

        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => published = changed.Graph<BroadStorageGraph>());

        // Assert
        Assert.True(result.ExitCode == 0, result.Output);
        Assert.True(changedResult.ExitCode == 0, changedResult.Output);
        Assert.Equal(
            broadScope
                ? s_namesOperationId
                : ["OperationId", "G0"],
            owner.FindPrimaryKey()!.Properties.Select(property => property.Name));

        Assert.Equal(
            broadScope
                ? s_namesOperationIdSequence
                : ["OperationId", "G0", "Sequence"],
            current.FindPrimaryKey()!.Properties.Select(property => property.Name));

        Assert.Equal(
            current.FindPrimaryKey()!.Properties.Select(property => property.Name),
            resultRow.FindPrimaryKey()!.Properties.Select(property => property.Name));

        Assert.Equal("longtext", current.FindProperty("K0")!.GetColumnType());
        Assert.Equal(
            broadScope
                ? "longtext"
                : "varchar(32)",
            current.FindProperty("G0")!.GetColumnType());

        Assert.Equal(before.StorageShape!.DigestHex, after.StorageShape!.DigestHex);
        Assert.Contains(
            ((IReadOnlyEntityType)changedRow).FindPrimaryKey()!.Properties,
            property => property.Name == "K0");

        var rejected = Assert.IsType<GraphMappingException>(failure);
        Assert.Equal(GraphMappingFailureReason.InvalidManifest, rejected.Reason);
        Assert.Contains(
            "Installed workspace ownership or continuation metadata",
            rejected.Message,
            StringComparison.Ordinal);

        Assert.Null(published);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public async Task CompileAsync_ActualCompiledModel_PreservesTheDeclaredGraphInstanceComparison()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var ordinary = fixture.Create(model =>
        {
            GraphReferenceBindingTests.ConfigureText(model, true);

            // WHY: Keep comparison qualification independent of native creation generation.
            model
                .Entity<GraphReferenceBindingTests.TextReferenceNode>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            model
                .Entity<GraphReferenceBindingTests.TextReferenceEdge>()
                .Property(row => row.Id)
                .ValueGeneratedNever();
        });

        await using var services = GraphModelParityTests.DesignServices(ordinary);
        using var compiler = new GraphCompilerDriver();
        var options = new CompiledModelCodeGenerationOptions
        {
            ContextType = typeof(MappingContext),
            ModelNamespace = "GraphAcceptance.ReferenceComparison",
            Language = "C#",
            UseNullableReferenceTypes = true,
        };

        var design = ordinary.GetService<IDesignTimeModel>()
            .Model;

        var manifest = (string)design.FindAnnotation(GraphManifest.AnnotationName)!.Value!;
        var generated = services
            .GetRequiredService<ICompiledModelCodeGeneratorSelector>()
            .Select(options)
            .GenerateModel(design, options);

        var source = ordinary
            .Graph<GraphReferenceBindingTests.TextReferenceGraph>()
            .InGraph("alpha");

        var node = new NodeReference<string, long>(source.Reference, 17);

        // Act
        var result = await compiler.CompileAsync(
            generated.ToDictionary(file => file.Path, file => file.Code),
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        await using var restored = fixture.Create(model: ReadGeneratedModel(result.Load()));
        var graph = restored
            .Graph<GraphReferenceBindingTests.TextReferenceGraph>()
            .InGraph("ALPHA");

        var actual = graph.NodeKey(node);

        // Assert
        Assert.True(result.ExitCode == 0, result.Output);
        Assert.Equal(GraphManifest.Version, JsonNode.Parse(manifest)![0]!.GetValue<int>());
        Assert.Equal(17, actual);
        Assert.All(
            graph.Binding.Descriptor.Sources,
            item =>
            {
                var comparison = Assert.IsType<GraphKeyComparisonDescriptor>(item.GraphKey!.Components[0].Comparison);
                Assert.Equal(GraphKeyComparisonChannel.Model, comparison.Channel);
                Assert.Equal(typeof(string), comparison.ProviderType);
            });

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task CompileAsync_ActualNativeCompiledModel_PreservesLiteralAdjacencyAndFullStorageShape(
        bool compactNodes,
        bool compactOriginals
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var ordinary = fixture.Create(model => GraphLiteralKeyComponentTests.Configure(
            model,
            adjacency: true,
            compactNodes: compactNodes,
            compactOriginals: compactOriginals));

        await using var services = GraphModelParityTests.DesignServices(ordinary);
        using var compiler = new GraphCompilerDriver();
        var options = new CompiledModelCodeGenerationOptions
        {
            ContextType = typeof(MappingContext),
            ModelNamespace = "GraphAcceptance.LiteralAdjacency",
            Language = "C#",
            UseNullableReferenceTypes = true,
        };

        var expected = OfflineModelFixture.Descriptor<GraphLiteralKeyComponentTests.LiteralGraph>(ordinary);
        var generated = services
            .GetRequiredService<ICompiledModelCodeGeneratorSelector>()
            .Select(options)
            .GenerateModel(
                ordinary.GetService<IDesignTimeModel>()
                    .Model,
                options);

        // Act
        var result = await compiler.CompileAsync(
            generated.ToDictionary(file => file.Path, file => file.Code),
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        await using var restored = fixture.Create(model: ReadGeneratedModel(result.Load()));
        var actual = OfflineModelFixture.Descriptor<GraphLiteralKeyComponentTests.LiteralGraph>(restored);

        // Assert
        Assert.True(result.ExitCode == 0, result.Output);
        Assert.Equal(GraphModelParityTests.Facts(expected), GraphModelParityTests.Facts(actual));
        Assert.Equal(expected.StorageShape, actual.StorageShape);
        Assert.Equal(
            expected.Adjacency!.Originals.Select(original => original.ScopedPrincipalTuple.Count),
            actual.Adjacency!.Originals.Select(original => original.ScopedPrincipalTuple.Count));

        Assert.All(
            actual.Sources.Where(source => source.Kind is GraphSourceKind.HostNode),
            source =>
            {
                Assert.Equal(2, source.Key!.Components.Count);
                Assert.Single(source.Key.Properties);
                Assert.Equal(
                    s_indices1,
                    source
                        .Key
                        .Components
                        .Where(component => component.Property is not null)
                        .Select(component => component.Index));
            });

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
