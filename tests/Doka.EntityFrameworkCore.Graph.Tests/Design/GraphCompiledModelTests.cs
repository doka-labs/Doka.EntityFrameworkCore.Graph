namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphCompiledModelTests
{
    // WHY: These finite name/key inputs are only read or copied; reuse their arrays across cases.
    private static readonly int[] s_indices1 = [1];

    private static readonly string[] s_namesFirstKindSecondLocalIdKindFirstLocalIdSecondKind =
    [
        "First.Kind", "Second.LocalId", "Kind", "First.LocalId", "Second.Kind",
    ];

    private static readonly string[] s_namesFromStorageId = ["FromStorageId"];
    private static readonly string[] s_namesKnownAlphaKnownBeta = ["KnownAlpha", "KnownBeta"];
    private static readonly string[] s_namesOperationId = ["OperationId"];
    private static readonly string[] s_namesOperationIdSequence = ["OperationId", "Sequence"];
    private static readonly string[] s_namesPublicId = ["PublicId"];
    private static readonly string[] s_namesStorageId = ["StorageId"];

    private readonly ITestOutputHelper _output;

    public GraphCompiledModelTests(
        ITestOutputHelper output
    )
    {
        _output = output;
    }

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

    [Theory]
    [InlineData("model")]
    [InlineData("inherited-model")]
    [InlineData("provider")]
    [InlineData("inherited-provider")]
    [InlineData("inherited-converted-provider")]
    public async Task NodeKey_ActualGeneratedModels_PreserveCustomSelectedChannelComparisonAndHashes(
        string profile
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var ordinary = fixture.Create(model =>
            GraphReferenceBindingTests.ConfigureSelectedTextComparison(model, profile));

        await using var services = GraphModelParityTests.DesignServices(ordinary);
        using var compiler = new GraphCompilerDriver();
        var options = new CompiledModelCodeGenerationOptions
        {
            ContextType = typeof(MappingContext),
            ModelNamespace = "GraphAcceptance.SelectedComparison",
            Language = "C#",
            UseNullableReferenceTypes = true,
        };

        var design = ordinary.GetService<IDesignTimeModel>()
            .Model;

        var generated = services
            .GetRequiredService<ICompiledModelCodeGeneratorSelector>()
            .Select(options)
            .GenerateModel(design, options);

        var converted = profile is "inherited-converted-provider";
        var sourceKey = converted
            ? "616c706861"
            : "alpha";

        var consumerKey = converted
            ? "616C706861"
            : "alpha ";

        var source = ordinary
            .Graph<GraphReferenceBindingTests.TextReferenceGraph>()
            .InGraph(sourceKey);

        var ordinaryConsumer = ordinary
            .Graph<GraphReferenceBindingTests.TextReferenceGraph>()
            .InGraph(consumerKey);

        var node = new NodeReference<string, long>(source.Reference, 17);

        // Act
        var ordinaryKey = ordinaryConsumer.NodeKey(node);
        var result = await compiler.CompileAsync(
            generated.ToDictionary(file => file.Path, file => file.Code),
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        await using var restored = fixture.Create(model: ReadGeneratedModel(result.Load()));
        var graph = restored
            .Graph<GraphReferenceBindingTests.TextReferenceGraph>()
            .InGraph(consumerKey);

        var actual = graph.NodeKey(node);
        var comparisons = graph
            .Binding
            .Descriptor
            .Sources
            .Select(item => item.GraphKey!.Components[0])
            .ToArray();

        // Assert
        Assert.True(result.ExitCode == 0, result.Output);
        Assert.Equal(17, ordinaryKey);
        Assert.Equal(ordinaryKey, actual);
        Assert.All(
            comparisons,
            component =>
            {
                var declaration = Assert.IsType<GraphKeyComparisonDescriptor>(component.Comparison);
                var property = Assert.IsType<GraphPropertyDescriptor>(component.Property)
                    .Metadata;

                var comparer = declaration.ResolveComparer(property);
                object sourceValue = converted
                    ? Convert.FromHexString(sourceKey)
                    : sourceKey;

                object consumerValue = converted
                    ? Convert.FromHexString(consumerKey)
                    : consumerKey;

                Assert.Equal(
                    profile is "provider" or "inherited-provider" or "inherited-converted-provider"
                        ? GraphKeyComparisonChannel.Provider
                        : GraphKeyComparisonChannel.Model,
                    declaration.Channel);

                Assert.Equal(
                    converted
                        ? typeof(byte[])
                        : typeof(string),
                    comparer.Type);

                Assert.True(comparer.Equals(sourceValue, consumerValue));
                Assert.Equal(comparer.GetHashCode(sourceValue), comparer.GetHashCode(consumerValue));

                if (profile is "inherited-model" or "inherited-provider" or "inherited-converted-provider")
                {
                    Assert.Equal(
                        typeof(GraphReferenceBindingTests.TextReferenceInstance).FullName,
                        declaration.Declaration.EntityName);
                }

                if (profile is "provider" or "inherited-provider" or "inherited-converted-provider")
                {
                    Assert.False(
                        property
                            .GetValueComparer()
                            .Equals(sourceKey, consumerKey));
                }

                if (profile is "inherited-provider" or "inherited-converted-provider"
                    && !ReferenceEquals(property, declaration.Declaration.Metadata))
                {
                    // WHY: These are actual public EF fallback observations, independently of the
                    // Graph proof predicate. The retained Provider origin still supplies execution.
                    var mapping = property.GetTypeMapping();
                    Assert.Same(
                        converted
                            ? mapping.ProviderValueComparer
                            : mapping.KeyComparer,
                        property.GetProviderValueComparer());

                    if (!converted)
                    {
                        Assert.Same(property.GetKeyValueComparer(), property.GetProviderValueComparer());
                    }
                }
            });

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData("model")]
    [InlineData("provider")]
    [InlineData("intermediate-model")]
    [InlineData("intermediate-provider")]
    [InlineData("inherited-provider-override")]
    [InlineData("converted-provider-override")]
    public async Task GraphCompiledModel_ActualGeneratedComparerDrift_CannotSatisfyTheMappingFallbackGuard(
        string variant
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        var profile = variant switch
        {
            "inherited-provider-override" => "inherited-provider",
            "converted-provider-override" => "inherited-converted-provider",
            _ when variant.StartsWith("intermediate-", StringComparison.Ordinal) => "inherited-model",
            _ => variant,
        };

        await using var ordinary = fixture.Create(model =>
            GraphReferenceBindingTests.ConfigureSelectedTextComparison(model, profile));

        await using var services = GraphModelParityTests.DesignServices(ordinary);
        using var compiler = new GraphCompilerDriver();
        var options = new CompiledModelCodeGenerationOptions
        {
            ContextType = typeof(MappingContext),
            ModelNamespace = "GraphAcceptance.SelectedComparisonDrift",
            Language = "C#",
            UseNullableReferenceTypes = true,
        };

        var design = ordinary.GetService<IDesignTimeModel>()
            .Model;

        var generated = services
            .GetRequiredService<ICompiledModelCodeGeneratorSelector>()
            .Select(options)
            .GenerateModel(design, options);

        var baselineResult = await compiler.CompileAsync(
            generated.ToDictionary(file => file.Path, file => file.Code),
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        await using var baseline = fixture.Create(model: ReadGeneratedModel(baselineResult.Load()));
        var converted = profile is "inherited-converted-provider";
        var sourceKey = converted
            ? "616c706861"
            : "alpha";

        var consumerKey = converted
            ? "616C706861"
            : "alpha ";

        var source = ordinary
            .Graph<GraphReferenceBindingTests.TextReferenceGraph>()
            .InGraph(sourceKey);

        var node = new NodeReference<string, long>(source.Reference, 17);
        var positive = baseline
            .Graph<GraphReferenceBindingTests.TextReferenceGraph>()
            .InGraph(consumerKey)
            .NodeKey(node);

        var intermediate = variant.StartsWith("intermediate-", StringComparison.Ordinal)
            || variant is "inherited-provider-override" or "converted-provider-override";

        var suffix = intermediate
            ? "TextReferenceNodeEntityType.cs"
            : "TextReferenceInstanceEntityType.cs";

        // WHY: The corrupted fixture needs exactly one generated entity artifact before the binding under test runs.
        var actualFile = generated.Single(file => file.Path.EndsWith(suffix, StringComparison.Ordinal));
        var changedCode = actualFile.Code.Replace(".TrimEnd()", ".TrimStart()", StringComparison.Ordinal);

        if (intermediate)
        {
            var setter = variant is "intermediate-model"
                ? "SetComparer"
                : "SetProviderValueComparer";

            var comparison = converted
                ? "new Microsoft.EntityFrameworkCore.ChangeTracking.ValueComparer<byte[]>("
                + "(left, right) => left == right, value => value.Length + 1,"
                + "value => System.Linq.Enumerable.ToArray(value))"
                : "new Microsoft.EntityFrameworkCore.ChangeTracking.ValueComparer<string>("
                + "(left, right) => left == right || left != null && right != null"
                + " && left.TrimStart() == right.TrimStart(),"
                + "value => value.TrimStart().GetHashCode(), value => value)";

            var replacement = "runtimeEntityType.FindProperty(\"GraphId\")."
                + setter
                + "("
                + comparison
                + ");\n"
                + "            return runtimeEntityType;";

            changedCode = actualFile.Code.Replace("return runtimeEntityType;", replacement, StringComparison.Ordinal);
        }

        var alteredResult = await compiler.CompileAsync(
            generated.ToDictionary(
                file => file.Path,
                file => file.Path == actualFile.Path
                    ? changedCode
                    : file.Code),
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        await using var altered = fixture.Create(model: ReadGeneratedModel(alteredResult.Load()));

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(altered.Graph<GraphReferenceBindingTests.TextReferenceGraph>);

        // Assert
        Assert.True(baselineResult.ExitCode == 0, baselineResult.Output);
        Assert.Equal(17, positive);
        Assert.True(alteredResult.ExitCode == 0, alteredResult.Output);
        Assert.NotEqual(actualFile.Code, changedCode);
        Assert.DoesNotContain(GraphManifest.AnnotationName, actualFile.Code, StringComparison.Ordinal);
        Assert.Equal(
            GraphMappingFailureReason.InvalidManifest,
            Assert.IsType<GraphMappingException>(error)
                .Reason);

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

    [Fact]
    public void Descriptor_PureReferenceComparisonDeclarations_DoNotChangeThePersistentAdjacencyLayout()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var plain = fixture.Create(model => GraphReferenceBindingTests.ConfigureText(model, false, true));
        using var declared = fixture.Create(model => GraphReferenceBindingTests.ConfigureText(model, true, true));

        // Act
        var original = OfflineModelFixture.Descriptor<GraphReferenceBindingTests.TextReferenceGraph>(plain)
            .StorageShape;

        var actual = OfflineModelFixture.Descriptor<GraphReferenceBindingTests.TextReferenceGraph>(declared)
            .StorageShape;

        // Assert
        Assert.NotNull(original);
        Assert.Equal(original, actual);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData("channel")]
    [InlineData("declaration")]
    [InlineData("provider-type")]
    [InlineData("equals")]
    [InlineData("hash")]
    [InlineData("arity")]
    public async Task GraphCompiledModel_ComparisonManifest_RejectsDriftAfterARealGeneratedPositiveBaseline(
        string variant
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var ordinary = fixture.Create(model => GraphReferenceBindingTests.ConfigureText(model, true));
        await using var services = GraphModelParityTests.DesignServices(ordinary);
        using var compiler = new GraphCompilerDriver();
        var options = new CompiledModelCodeGenerationOptions
        {
            ContextType = typeof(MappingContext),
            ModelNamespace = "GraphAcceptance.ReferenceComparisonDrift",
            Language = "C#",
            UseNullableReferenceTypes = true,
        };

        var design = ordinary.GetService<IDesignTimeModel>()
            .Model;

        var generated = services
            .GetRequiredService<ICompiledModelCodeGeneratorSelector>()
            .Select(options)
            .GenerateModel(design, options);

        var baselineResult = await compiler.CompileAsync(
            generated.ToDictionary(file => file.Path, file => file.Code),
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        await using var baseline = fixture.Create(model: ReadGeneratedModel(baselineResult.Load()));
        var positive = baseline
            .Graph<GraphReferenceBindingTests.TextReferenceGraph>()
            .InGraph("alpha");

        var manifest = (string)design.FindAnnotation(GraphManifest.AnnotationName)!.Value!;
        var root = JsonNode.Parse(manifest)!;
        var comparison = root[1]![0]![12]![0]![5]![2]![0]![7]!;

        switch (variant)
        {
            case "channel": comparison[0] = 999; break;
            case "declaration": comparison[1]![0] = "Not.The.Selected.Declaring.Entity"; break;
            case "provider-type": comparison[2] = GraphCompiledModelBindings.TypeToken(typeof(int)); break;
            case "equals":
                comparison[3] = JsonNode.Parse(
                    comparison[3]!
                        .ToJsonString()
                        .Replace("OrdinalIgnoreCase", "Ordinal", StringComparison.Ordinal));

                break;
            case "hash":
                comparison[4] = JsonNode.Parse(
                    comparison[4]!
                        .ToJsonString()
                        .Replace("OrdinalIgnoreCase", "Ordinal", StringComparison.Ordinal));

                break;
            case "arity":
                comparison
                    .AsArray()
                    .RemoveAt(4); break;
        }

        var helper = services.GetRequiredService<ICSharpHelper>();
        var originalLiteral = helper.Literal(manifest);
        var changedLiteral = helper.Literal(root.ToJsonString());
        var alteredResult = await compiler.CompileAsync(
            generated.ToDictionary(
                file => file.Path,
                file =>
                    file.Code.Replace(originalLiteral, changedLiteral, StringComparison.Ordinal)),
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        await using var altered = fixture.Create(model: ReadGeneratedModel(alteredResult.Load()));

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(altered.Graph<GraphReferenceBindingTests.TextReferenceGraph>);

        // Assert
        Assert.Equal(0, baselineResult.ExitCode);
        Assert.Equal("alpha", positive.Reference.Key);
        Assert.True(alteredResult.ExitCode == 0, alteredResult.Output);
        Assert.NotEqual(originalLiteral, changedLiteral);
        Assert.Contains(generated, file => file.Code.Contains(originalLiteral, StringComparison.Ordinal));
        Assert.Equal(
            GraphMappingFailureReason.InvalidManifest,
            Assert.IsType<GraphMappingException>(error)
                .Reason);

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

    [Theory]
    [InlineData("key-version")]
    [InlineData("key-arity")]
    [InlineData("component-tag")]
    [InlineData("component-position")]
    [InlineData("component-type")]
    [InlineData("table-role")]
    [InlineData("witness-property")]
    [InlineData("legacy-authorization")]
    [InlineData("shape-truncated")]
    [InlineData("shape-rules")]
    [InlineData("shape-native")]
    [InlineData("shape-check")]
    public async Task GraphCompiledModel_LiteralAdjacencyClosedGrammar_RejectsAfterRealGeneratedBindingBaseline(
        string variant
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var ordinary =
            fixture.Create(model => GraphLiteralKeyComponentTests.Configure(model, adjacency: true));

        await using var services = GraphModelParityTests.DesignServices(ordinary);
        using var compiler = new GraphCompilerDriver();
        var options = new CompiledModelCodeGenerationOptions
        {
            ContextType = typeof(MappingContext),
            ModelNamespace = "GraphAcceptance.LiteralGrammar",
            Language = "C#",
            UseNullableReferenceTypes = true,
        };

        var design = ordinary.GetService<IDesignTimeModel>()
            .Model;

        var generated = services
            .GetRequiredService<ICompiledModelCodeGeneratorSelector>()
            .Select(options)
            .GenerateModel(design, options);

        var baselineResult = await compiler.CompileAsync(
            generated.ToDictionary(file => file.Path, file => file.Code),
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        await using var baseline = fixture.Create(model: ReadGeneratedModel(baselineResult.Load()));
        var expected = OfflineModelFixture.Descriptor<GraphLiteralKeyComponentTests.LiteralGraph>(baseline);
        var manifest = (string)design.FindAnnotation(GraphManifest.AnnotationName)!.Value!;
        var root = JsonNode.Parse(manifest)!;
        var profile = root[1]![0]!;
        var node = profile[12]!
            .AsArray()
            .Single(source => source![1]!.GetValue<string>()
                == typeof(GraphLiteralKeyComponentTests.LiteralUser).FullName)!;

        var key = node[6]!;

        switch (variant)
        {
            case "key-version": key[0] = 999; break;
            case "key-arity":
                key
                    .AsArray()
                    .RemoveAt(2); break;
            case "component-tag": key[2]![0]![3] = "other"; break;
            case "component-position": key[2]![1]![0] = 0; break;
            case "component-type": key[2]![0]![2] = GraphCompiledModelBindings.TypeToken(typeof(int)); break;
            case "table-role": profile[15]![4]![1]![0]![0] = 999; break;
            case "witness-property": profile[15]![5]![0]![8]![0]![1] = "MissingWitness"; break;
            case "legacy-authorization":
                root[0] = 1;
                profile
                    .AsArray()
                    .RemoveAt(15);

                break;
            case "shape-truncated":
            case "shape-rules":
            case "shape-native":
            case "shape-check":
                var shape = JsonNode.Parse(profile[15]![4]![3]!.GetValue<string>())!;

                if (variant == "shape-truncated")
                {
                    shape
                        .AsArray()
                        .Clear();

                    shape
                        .AsArray()
                        .Add(1);

                    shape
                        .AsArray()
                        .Add(profile[1]!.GetValue<string>());
                }
                else if (variant == "shape-rules")
                {
                    shape[2] = (int)GraphKind.Undirected;
                }
                else if (variant == "shape-native")
                {
                    shape[14]![0]![5] = "unrelated-shape-only";
                }
                else
                {
                    shape[13]![0]![6]![0] = "1 = 1";
                }

                var forged = shape.ToJsonString();
                profile[15]![4]![3] = forged;
                profile[15]![4]![4] = Convert.ToHexString(
                    SHA256.HashData(
                        Encoding.UTF8.GetBytes(forged)));

                break;
        }

        var helper = services.GetRequiredService<ICSharpHelper>();
        var originalLiteral = helper.Literal(manifest);
        var alteredLiteral = helper.Literal(root.ToJsonString());
        var altered = await compiler.CompileAsync(
            generated.ToDictionary(
                file => file.Path,
                file =>
                    file.Code.Replace(originalLiteral, alteredLiteral, StringComparison.Ordinal)),
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        await using var invalid = fixture.Create(model: ReadGeneratedModel(altered.Load()));

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(invalid.Graph<GraphLiteralKeyComponentTests.LiteralGraph>);

        // Assert
        Assert.Equal(0, baselineResult.ExitCode);
        Assert.NotNull(expected.Adjacency);
        Assert.True(altered.ExitCode == 0, altered.Output);
        Assert.Contains(generated, file => file.Code.Contains(originalLiteral, StringComparison.Ordinal));
        Assert.Equal(
            GraphMappingFailureReason.InvalidManifest,
            Assert.IsType<GraphMappingException>(error)
                .Reason);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public async Task BindAfterStart_SeparateContexts_ShareOneSuccessfulCompiledFixedKeyReconstruction()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var ordinary = fixture.Create(
            MappingDefinitions.ConfigureFixed,
            conventions: conventions => conventions
                .Properties<FamilyId>()
                .HaveConversion<CountedFamilyIdConverter>());

        await using var services = GraphModelParityTests.DesignServices(ordinary);
        using var compiler = new GraphCompilerDriver();
        var options = new CompiledModelCodeGenerationOptions
        {
            ContextType = typeof(MappingContext),
            ModelNamespace = "GraphAcceptance.SharedCompiledBinding",
            Language = "C#",
            UseNullableReferenceTypes = true,
        };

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

        var model = ReadGeneratedModel(result.Load());
        await using var first = fixture.Create(model: model);
        await using var second = fixture.Create(model: model);
        var firstModel = first.Model;
        var secondModel = second.Model;
        var key = new FamilyId(Guid.Empty);
        var start = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        FixedKeyReconstructionProbe.Reset();

        async Task<GraphScope<FamilyId, long, SimpleEdgeKey<long>>> BindAfterStart(
            MappingContext context,
            CancellationToken cancellationToken
        )
        {
            await start
                .Task
                .WaitAsync(cancellationToken)
                .ConfigureAwait(false);

            return context
                .Graph<FixedGraph>()
                .InGraph(key);
        }

        // Act
        var firstBinding = BindAfterStart(first, TestContext.Current.CancellationToken);
        var secondBinding = BindAfterStart(second, TestContext.Current.CancellationToken);

        start.SetResult(true);
        var scopes = await Task.WhenAll(firstBinding, secondBinding);
        var cached = GraphModelMapping.Get(model, typeof(FixedGraph));
        var calls = FixedKeyReconstructionProbe.Calls;
        _output.WriteLine("Compiled shared-model fixed-key reconstructions: " + calls);

        // Assert
        Assert.Equal(0, result.ExitCode);
        Assert.Same(model, firstModel);
        Assert.Same(model, secondModel);
        Assert.NotSame(first, second);
        Assert.Same(first, scopes[0].Binding.Context);
        Assert.Same(second, scopes[1].Binding.Context);
        Assert.NotSame(scopes[0].Binding, scopes[1].Binding);
        Assert.Same(scopes[0].Binding.Descriptor, scopes[1].Binding.Descriptor);
        Assert.Same(scopes[0].Binding.Descriptor, cached);
        Assert.Equal(key, Assert.IsType<FamilyId>(cached.FixedInstanceKey?.UntypedValue));
        Assert.Equal(key, scopes[0].Reference.Key);
        Assert.Equal(key, scopes[1].Reference.Key);
        Assert.Equal(1, calls);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData("version", "version")]
    [InlineData("arity", "field count")]
    [InlineData("missing-property", "missing")]
    [InlineData("unknown-type", "known type")]
    public async Task CompileAsync_MalformedManifestRecords_RejectAfterTheActualNativeGeneratedBaselineSucceeds(
        string variant,
        string expectedMessage
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var ordinary = fixture.Create(MappingDefinitions.ConfigureBasic);
        await using var services = GraphModelParityTests.DesignServices(ordinary);
        using var compiler = new GraphCompilerDriver();
        var design = ordinary.GetService<IDesignTimeModel>()
            .Model;

        var options = new CompiledModelCodeGenerationOptions
        {
            ContextType = typeof(MappingContext),
            ModelNamespace = "GraphAcceptance.ManifestRecords",
            Language = "C#",
            UseNullableReferenceTypes = true,
        };

        var generated = services
            .GetRequiredService<ICompiledModelCodeGeneratorSelector>()
            .Select(options)
            .GenerateModel(design, options);

        var baselineResult = await compiler.CompileAsync(
            generated.ToDictionary(file => file.Path, file => file.Code),
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        await using var baseline = fixture.Create(model: ReadGeneratedModel(baselineResult.Load()));
        var reference = baseline
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty)
            .Reference;

        var manifestValue = design.FindAnnotation("Doka:Graph:Manifest")!.Value;
        var manifest = (string)manifestValue!;
        var root = JsonNode.Parse(manifest)!;
        var definition = root[1]![0]!.AsArray();

        switch (variant)
        {
            case "version":
                root[0] = 999;
                break;
            case "arity":
                definition.RemoveAt(definition.Count - 1);
                break;
            case "missing-property":
                var node = definition[12]!
                    .AsArray()
                    .Single(source =>
                        source![1]!.GetValue<string>() == typeof(BasicNode).FullName)!;

                var mapped = node[6]![1]!;
                mapped[1]![0]![1] = "UnmappedNodeIdentifier";
                break;
            case "unknown-type":
                definition[6] = "AbsentGraphHost:Missing.NodeIdentity";
                break;
        }

        var helper = services.GetRequiredService<ICSharpHelper>();
        var originalLiteral = helper.Literal(manifest);
        var alteredLiteral = helper.Literal(root.ToJsonString());
        var manifestFiles = generated
            .Where(file => file.Code.Contains(originalLiteral, StringComparison.Ordinal))
            .ToArray();

        var alteredSources = generated.ToDictionary(
            file => file.Path,
            file =>
                file.Code.Replace(originalLiteral, alteredLiteral, StringComparison.Ordinal));

        // Act
        var alteredResult = await compiler.CompileAsync(
            alteredSources,
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        await using var altered = fixture.Create(model: ReadGeneratedModel(alteredResult.Load()));

        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(altered.Graph<BasicGraph>);
        _output.WriteLine(
            variant
            + ": native generated compiler exit="
            + alteredResult.ExitCode
            + Environment.NewLine
            + alteredResult.Output);

        // Assert
        Assert.Equal(Guid.Empty, reference.Key);
        Assert.Equal(0, baselineResult.ExitCode);
        Assert.Equal(0, alteredResult.ExitCode);
        Assert.IsType<string>(manifestValue);
        Assert.Single(manifestFiles);
        var mapping = Assert.IsType<GraphMappingException>(error);
        Assert.Equal(GraphMappingFailureReason.InvalidManifest, mapping.Reason);
        Assert.Contains(expectedMessage, mapping.Message, StringComparison.Ordinal);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public async Task CompileAsync_AmbiguousActualClrIdentities_CannotResolveAManifestTypeAfterANativeBaseline()
    {
        // Arrange
        const string identitySource = """
            namespace GraphAcceptance.KnownIdentity;
            public sealed class MappedRow
            {
                public long Id { get; set; }
            }
            """;

        using var compiler = new GraphCompilerDriver();
        using var fixture = new OfflineModelFixture();
        var firstLoad = new SharedProductLoadContext();
        var secondLoad = new SharedProductLoadContext();

        try
        {
            var hostResult = await compiler.CompileAsync(
                new Dictionary<string, string>
                {
                    ["Identity.cs"] = identitySource,
                },
                additionalReferences: null,
                assemblyName: "GraphAcceptanceKnownIdentityHost",
                cancellationToken: TestContext.Current.CancellationToken);

            var firstType = hostResult
                .Load(firstLoad)
                .GetType("GraphAcceptance.KnownIdentity.MappedRow")!;

            var secondType = hostResult
                .Load(secondLoad)
                .GetType("GraphAcceptance.KnownIdentity.MappedRow")!;

            await using var ordinary = fixture.Create(model =>
            {
                MappingDefinitions.ConfigureBasic(model);
                foreach (var name in s_namesKnownAlphaKnownBeta)
                {
                    var entity = model.SharedTypeEntity(name, firstType);
                    entity
                        .ToTable(name)
                        .UseStorageEngine("InnoDB");

                    entity.HasKey("Id");
                    entity
                        .Property<long>("Id")
                        .ValueGeneratedNever();
                }
            });

            await using var services = GraphModelParityTests.DesignServices(ordinary);
            var design = ordinary.GetService<IDesignTimeModel>()
                .Model;

            var options = new CompiledModelCodeGenerationOptions
            {
                ContextType = typeof(MappingContext),
                ModelNamespace = "GraphAcceptance.AmbiguousKnownTypes",
                Language = "C#",
                UseNullableReferenceTypes = true,
            };

            var generated = services
                .GetRequiredService<ICompiledModelCodeGeneratorSelector>()
                .Select(options)
                .GenerateModel(design, options);

            var baselineResult = await compiler.CompileAsync(
                generated.ToDictionary(
                    file => file.Path,
                    file => file.Code),
                [hostResult.AssemblyPath],
                assemblyName: null,
                cancellationToken: TestContext.Current.CancellationToken);

            var baselineModel = ReadGeneratedModel(baselineResult.Load(firstLoad));
            await using var baseline = fixture.Create(model: baselineModel);
            var reference = baseline
                .Graph<BasicGraph>()
                .InGraph(Guid.Empty)
                .Reference;

            var identityFiles = generated
                .Where(file => file.Code.Contains(
                        "\"KnownBeta\"",
                        StringComparison.Ordinal)
                    && KnownMappedRowType()
                        .IsMatch(file.Code))
                .ToArray();

            var identityFilePath = identityFiles
                .Select(file => file.Path)
                .FirstOrDefault();

            var manifestValue = design.FindAnnotation("Doka:Graph:Manifest")!.Value;
            var manifest = (string)manifestValue!;
            var root = JsonNode.Parse(manifest)!;
            root[1]![0]![6] = firstType.Assembly.GetName()
                    .Name
                + ":"
                + firstType.FullName;

            var helper = services.GetRequiredService<ICSharpHelper>();
            var originalLiteral = helper.Literal(manifest);
            var alteredLiteral = helper.Literal(root.ToJsonString());
            var manifestFiles = generated
                .Where(file => file.Code.Contains(originalLiteral, StringComparison.Ordinal))
                .ToArray();

            var alteredSources = generated.ToDictionary(
                file => file.Path,
                file =>
                {
                    var code = file.Code.Replace(originalLiteral, alteredLiteral, StringComparison.Ordinal);

                    return file.Path == identityFilePath
                        ? KnownMappedRowType()
                            .Replace(
                                code,
                                "global::Doka.EntityFrameworkCore.Graph.Tests.AmbiguousKnownTypeProbe.ClrType")
                        : code;
                });

            // Act
            var alteredResult = await compiler.CompileAsync(
                alteredSources,
                [hostResult.AssemblyPath],
                assemblyName: null,
                cancellationToken: TestContext.Current.CancellationToken);

            AmbiguousKnownTypeProbe.Current.Value = secondType;
            var alteredModel = ReadGeneratedModel(alteredResult.Load(firstLoad));
            await using var altered = fixture.Create(model: alteredModel);

            // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
            // ReSharper disable once AccessToDisposedClosure
            var error = Record.Exception(altered.Graph<BasicGraph>);
            var alpha = alteredModel.FindEntityType("KnownAlpha")!;
            var beta = alteredModel.FindEntityType("KnownBeta")!;
            _output.WriteLine(
                "Ambiguous known type: native generated compiler exit="
                + alteredResult.ExitCode
                + Environment.NewLine
                + alteredResult.Output);

            // Assert
            Assert.Equal(Guid.Empty, reference.Key);
            Assert.Single(identityFiles);
            Assert.IsType<string>(manifestValue);
            Assert.Single(manifestFiles);
            Assert.Same(firstType, baselineModel.FindEntityType("KnownAlpha")!.ClrType);
            Assert.Same(firstType, baselineModel.FindEntityType("KnownBeta")!.ClrType);
            Assert.Equal(firstType.FullName, secondType.FullName);
            Assert.Equal(
                firstType.Assembly.GetName()
                    .FullName,
                secondType.Assembly.GetName()
                    .FullName);

            Assert.NotSame(firstType, secondType);
            Assert.Same(firstType, alpha.ClrType);
            Assert.Same(secondType, beta.ClrType);
            Assert.Same(firstType, alpha.FindProperty("Id")!.PropertyInfo!.DeclaringType);
            Assert.Same(secondType, beta.FindProperty("Id")!.PropertyInfo!.DeclaringType);
            Assert.All(
                beta
                    .GetProperties()
                    .Where(property => property.FieldInfo is not null),
                property =>
                    Assert.Same(secondType, property.FieldInfo!.DeclaringType));

            var mapping = Assert.IsType<GraphMappingException>(error);
            Assert.Equal(GraphMappingFailureReason.InvalidManifest, mapping.Reason);
            Assert.Contains("known type", mapping.Message, StringComparison.Ordinal);
            Assert.Equal(0, fixture.Guard.OpenAttempts);
        }
        finally
        {
            AmbiguousKnownTypeProbe.Current.Value = null;
            firstLoad.Unload();
            secondLoad.Unload();
        }
    }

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
    public async Task CompileAsync_CompiledManifest_BindsActualHostTypesAfterTheSameAssemblyChangesVersion()
    {
        // Arrange
        const string hostSource =
            """
            using System;
            using System.Reflection;
            using Doka.EntityFrameworkCore.Graph;
            using Doka.EntityFrameworkCore.MySql;
            using Microsoft.EntityFrameworkCore;
            [assembly: AssemblyVersion("__VERSION__")]
            namespace VersionedHost;
            public sealed class Access : GraphAccess<Guid, Guid> { }
            public sealed class Scope { public Guid Id { get; set; } }
            public sealed class Node { public Guid ScopeId { get; set; } public Guid Id { get; set; } }
            public sealed class Link
            {
                public long StorageId { get; set; }
                public Guid ScopeId { get; set; }
                public Guid From { get; set; }
                public Guid To { get; set; }
            }
            public static class Mapping
            {
                public static void Configure(ModelBuilder model)
                {
                    model.Entity<Scope>().ToTable("VersionScopes").UseStorageEngine("InnoDB").HasKey(row => row.Id);
                    model.Entity<Scope>().Property(row => row.Id).ValueGeneratedNever();
                    model.Entity<Node>().ToTable("VersionNodes").UseStorageEngine("InnoDB")
                        .HasKey(row => new { row.ScopeId, row.Id });
                    model.Entity<Node>().Property(row => row.Id).ValueGeneratedNever();
                    model.Entity<Link>().ToTable("VersionLinks").UseStorageEngine("InnoDB")
                        .HasKey(row => row.StorageId);
                    model.HasGraph<Access>(graph =>
                    {
                        graph.HasIdentity("versioned-host").IsDirected();
                        graph.Instances<Scope>(row => row.HasGraphKey(value => value.Id));
                        graph.Nodes<Node>(row => row.HasGraphKey(value => value.ScopeId)
                            .HasNodeKey(value => value.Id));
                        graph.Edges<Link>(row => row.HasGraphKey(value => value.ScopeId)
                            .HasSource(value => value.From).HasTarget(value => value.To));
                    });
                }
            }
            """;

        using var compiler = new GraphCompilerDriver();
        using var fixture = new OfflineModelFixture();
        var oldLoad = new SharedProductLoadContext();
        var currentLoad = new SharedProductLoadContext();

        try
        {
            var oldResult = await compiler.CompileAsync(
                new Dictionary<string, string>
                {
                    ["Host.cs"] = hostSource.Replace("__VERSION__", "1.0.0.0", StringComparison.Ordinal),
                },
                additionalReferences: null,
                assemblyName: "GraphAcceptanceVersionedHost",
                cancellationToken: TestContext.Current.CancellationToken);

            var currentResult = await compiler.CompileAsync(
                new Dictionary<string, string>
                {
                    ["Host.cs"] = hostSource.Replace("__VERSION__", "2.0.0.0", StringComparison.Ordinal),
                },
                additionalReferences: null,
                assemblyName: "GraphAcceptanceVersionedHost",
                cancellationToken: TestContext.Current.CancellationToken);

            var oldAssembly = oldResult.Load(oldLoad);
            var currentAssembly = currentResult.Load(currentLoad);
            var oldAccess = oldAssembly.GetType("VersionedHost.Access")!;
            var currentAccess = currentAssembly.GetType("VersionedHost.Access")!;
            var configure = oldAssembly
                .GetType("VersionedHost.Mapping")!
                .GetMethod("Configure")!
                .CreateDelegate<Action<ModelBuilder>>();

            await using var ordinary = fixture.Create(configure);
            var oldBinding = BindVersioned(ordinary, oldAccess);
            await using var services = GraphModelParityTests.DesignServices(ordinary);
            var options = new CompiledModelCodeGenerationOptions
            {
                ContextType = typeof(MappingContext),
                ModelNamespace = "GraphAcceptance.Versioned",
                Language = "C#",
                UseNullableReferenceTypes = true,
            };

            var generated = services
                .GetRequiredService<ICompiledModelCodeGeneratorSelector>()
                .Select(options)
                .GenerateModel(
                    ordinary.GetService<IDesignTimeModel>()
                        .Model,
                    options);

            // Act
            var compiledResult = await compiler.CompileAsync(
                generated.ToDictionary(
                    file => file.Path,
                    file => file.Code),
                [currentResult.AssemblyPath],
                assemblyName: null,
                cancellationToken: TestContext.Current.CancellationToken);

            var generatedAssembly = compiledResult.Load(currentLoad);
            var modelType = generatedAssembly
                .GetTypes()
                .Single(type => typeof(IModel).IsAssignableFrom(type)
                    && type.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static) is not null);

            var model = (IModel)modelType
                .GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)!
                .GetValue(null)!;

            await using var compiled = fixture.Create(model: model);
            var currentBinding = BindVersioned(compiled, currentAccess);
            var descriptor = GraphModelMapping.Get(compiled.Model, currentAccess);
            var reference = currentBinding.InGraph(Guid.Empty)
                .Reference;

            _output.WriteLine(oldAssembly.FullName ?? "Unnamed old host assembly");
            _output.WriteLine(currentAssembly.FullName ?? "Unnamed current host assembly");
            _output.WriteLine("Generated against current host: " + compiledResult.ExitCode);

            // Assert
            Assert.Equal(
                oldAssembly.GetName()
                    .Name,
                currentAssembly.GetName()
                    .Name);

            Assert.Equal(
                new Version(1, 0, 0, 0),
                oldAssembly.GetName()
                    .Version);

            Assert.Equal(
                new Version(2, 0, 0, 0),
                currentAssembly.GetName()
                    .Version);

            Assert.Equal(oldAccess.FullName, currentAccess.FullName);
            Assert.NotSame(oldAccess, currentAccess);
            Assert.Equal(oldAccess, oldBinding.GetType());
            Assert.Equal(currentAccess, currentBinding.GetType());
            Assert.Equal(currentAccess, descriptor.AccessType);
            Assert.Same(currentAssembly, compiled.Model.FindEntityType("VersionedHost.Node")!.ClrType.Assembly);
            Assert.Equal(Guid.Empty, reference.Key);
            Assert.Equal(
                ordinary.Model.FindAnnotation("Doka:Graph:Manifest")!.Value,
                compiled.Model.FindAnnotation("Doka:Graph:Manifest")!.Value);

            Assert.Equal(0, fixture.Guard.OpenAttempts);
        }
        finally
        {
            oldLoad.Unload();
            currentLoad.Unload();
        }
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
    public async Task ToUtc_CapturedTimeConverter_WorksOrdinaryAndIsExplicitlyRejectedByCompiledProfile()
    {
        // Arrange
        var offset = TimeSpan.FromHours(3);
        using var fixture = new OfflineModelFixture();
        await using var ordinary = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureBasic(model);
            model.HasGraph<BasicGraph>(graph => graph.Time(time => time.UseInputConverter(value =>
                DateTime.SpecifyKind(value - offset, DateTimeKind.Utc))));
        });

        var descriptor = OfflineModelFixture.Descriptor<BasicGraph>(ordinary);
        var local = new DateTime(
            2026,
            1,
            1,
            12,
            0,
            0,
            DateTimeKind.Unspecified);

        await using var services = GraphModelParityTests.DesignServices(ordinary);
        using var compiler = new GraphCompilerDriver();
        var options = new CompiledModelCodeGenerationOptions
        {
            ContextType = typeof(MappingContext),
            ModelNamespace = "GraphAcceptance.Opaque",
            Language = "C#",
            UseNullableReferenceTypes = true,
        };

        // Act
        var converted = descriptor.TimePolicy!.ToUtc(local);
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

        // WHY: Record.Exception invokes this callback synchronously before the owning using scope ends.
        // ReSharper disable once AccessToDisposedClosure
        var capturedError = Record.Exception(compiled.Graph<BasicGraph>);

        // Assert
        var error = Assert.IsType<GraphMappingException>(capturedError);

        Assert.Equal(
            new DateTime(
                2026,
                1,
                1,
                9,
                0,
                0,
                DateTimeKind.Utc),
            converted);

        Assert.True(descriptor.HasOpaqueTimeConverter);
        Assert.True(result.ExitCode == 0, result.Output);
        Assert.Equal("GX-COMPILED-PROFILE", error.DiagnosticCode);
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

    internal static IModel ReadGeneratedModel(
        Assembly assembly
    )
    {
        var modelType = assembly
            .GetTypes()
            .Single(type => typeof(IModel).IsAssignableFrom(type)
                && type.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static) is not null);

        return (IModel)modelType
            .GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)!
            .GetValue(null)!;
    }

    private static GraphAccess<Guid, Guid> BindVersioned(
        DbContext context,
        Type accessType
    ) => (GraphAccess<Guid, Guid>)typeof(GraphContextExtensions)
        .GetMethods(BindingFlags.Public | BindingFlags.Static)
        .Single(method => method is { Name: nameof(GraphContextExtensions.Graph), IsGenericMethodDefinition: true })
        .MakeGenericMethod(accessType)
        .Invoke(null, [context])!;

    /// <summary>Recognizes the mapped CLR type spelling in generated model source.</summary>
    [GeneratedRegex(@"typeof\(\s*(?:global::)?(?:GraphAcceptance\.KnownIdentity\.)?MappedRow\s*\)")]
    private static partial Regex KnownMappedRowType();

    /// <summary>Defines broad canonical nodes independently of their physical source identities.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class BroadStorageGraph : GraphAccess<string, string>;

    /// <summary>Supplies an explicitly filtered graph-instance population.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class BroadStorageScope
    {
        /// <summary>Gets or sets the finite physical scope identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the complete native graph coordinate.</summary>
        public string Key { get; set; } = string.Empty;
    }

    /// <summary>Retains complete scope and node values outside the physical operation key.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class BroadStorageNode
    {
        /// <summary>Gets or sets the finite physical node identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the complete native graph coordinate.</summary>
        public string Scope { get; set; } = string.Empty;

        /// <summary>Gets or sets the complete native node coordinate.</summary>
        public string Key { get; set; } = string.Empty;
    }

    private sealed class SharedProductLoadContext : AssemblyLoadContext
    {
        internal SharedProductLoadContext() : base(isCollectible: true) { }

        protected override Assembly? Load(
            AssemblyName assemblyName
        ) => Default.Assemblies.FirstOrDefault(assembly =>
            AssemblyName.ReferenceMatchesDefinition(assembly.GetName(), assemblyName));
    }
}
