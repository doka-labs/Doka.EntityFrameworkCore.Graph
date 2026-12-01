namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostReadProofCompiledModelTests
{
    /// <summary>
    /// Preserves the already admitted structural fixed key through actual generated UseModel binding.
    /// </summary>
    [Fact]
    public async Task CompileAsync_StructuralFixedKeyGeneratedModel_RetainsTheExistingMappedKeyAuthority()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var ordinary = fixture.Create(
            model => GraphHostReadProofMappingTests.ConfigureStructuralFixed(model, true),
            conventions: conventions => conventions
                .Properties<byte[]>()
                .HaveMaxLength(16));

        await using var services = GraphModelParityTests.DesignServices(ordinary);
        using var compiler = new GraphCompilerDriver();
        var files = Generate(ordinary, services);

        // Act
        var result = await compiler.CompileAsync(
            files,
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        await using var restored = fixture.Create(model: ReadModel(result.Load()));
        var descriptor = GraphModelMapping
            .GetHostProofIndex(restored.Model)
            .Definitions
            .Single();

        var dependency = descriptor
            .HostReadProofs
            .Single()
            .Dependencies
            .Single();

        var property = restored.Model.FindEntityType(
            GraphConstraintReconciler.ProofEntityName(
                descriptor.Identity,
                null))!.FindProperty("GraphAddress0")!;

        var equivalent = (byte[])GraphHostReadProofMappingTests.StructuralFixedKey.Clone();

        // Assert
        Assert.True(result.ExitCode == 0, result.Output);
        Assert.True(
            property
                .GetKeyValueComparer()
                .Equals(descriptor.FixedInstanceKey?.UntypedValue, equivalent));

        Assert.Equal(
            equivalent,
            Assert.IsType<byte[]>(
                dependency.DomainKey.Components.Single()
                    .Literal!.Value));

        Assert.Same(restored.Model, dependency.Metadata.Model);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Rejects a valid changed binary domain even when its serialized read and literal agree.</summary>
    [Fact]
    public async Task CompileAsync_GeneratedStructuralFixedDomain_CannotSubstituteChangedReadAndLiteralBytes()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var ordinary = fixture.Create(
            model => GraphHostReadProofMappingTests.ConfigureStructuralFixed(model, true),
            conventions: conventions => conventions
                .Properties<byte[]>()
                .HaveMaxLength(16));

        await using var services = GraphModelParityTests.DesignServices(ordinary);
        using var compiler = new GraphCompilerDriver();
        var files = Generate(ordinary, services);
        var manifest = (string)ordinary
            .GetService<IDesignTimeModel>()
            .Model
            .FindAnnotation(GraphManifest.AnnotationName)!.Value!;

        var root = JsonNode.Parse(manifest)!;
        var key = root[1]![0]![16]![1]![0]![5]![0]![1]!;
        var changed = (byte[])GraphHostReadProofMappingTests.StructuralFixedKey.Clone();
        changed[0] ^= byte.MaxValue;
        var replacements = ReplaceBinaryConstant(
            key,
            Convert.ToBase64String(GraphHostReadProofMappingTests.StructuralFixedKey),
            Convert.ToBase64String(changed));

        var helper = services.GetRequiredService<ICSharpHelper>();
        var originalLiteral = helper.Literal(manifest);
        var alteredLiteral = helper.Literal(root.ToJsonString());
        var altered = files.ToDictionary(
            pair => pair.Key,
            pair => pair.Value.Replace(originalLiteral, alteredLiteral, StringComparison.Ordinal));

        // Act
        var result = await compiler.CompileAsync(
            altered,
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        await using var invalid = fixture.Create(model: ReadModel(result.Load()));

        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => GraphModelMapping.GetHostProofIndex(invalid.Model));

        // Assert
        Assert.Equal(2, replacements);
        Assert.True(result.ExitCode == 0, result.Output);
        Assert.Equal(
            GraphMappingFailureReason.InvalidManifest,
            Assert.IsType<GraphMappingException>(failure)
                .Reason);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Restores exact source/owner domain links and their real aliases before typed graph access.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task CompileAsync_GeneratedSourceOwnerDomainBindings_RetainActualProjectionAndAliasIdentity(
        bool fixedGraph,
        bool aliases
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var ordinary = fixture.Create(model =>
            GraphHostReadProofMappingTests.ConfigureSourceBindings(model, fixedGraph, aliases));

        await using var services = GraphModelParityTests.DesignServices(ordinary);
        using var compiler = new GraphCompilerDriver();
        var files = Generate(ordinary, services);

        // Act
        var result = await compiler.CompileAsync(
            files,
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        await using var restored = fixture.Create(model: ReadModel(result.Load()));
        var index = GraphModelMapping.GetHostProofIndex(restored.Model);
        var definition = index.Definitions.Single();
        var proof = definition.HostReadProofs.Single();
        var source = definition.Sources.Single(item => item.Kind is GraphSourceKind.HostNode);
        var sourceBinding = index.Find(source.Metadata)!.DomainBindings.Single();
        _ = restored.Graph<GraphHostReadProofMappingTests.CoverageGraph>();

        // Assert
        Assert.True(result.ExitCode == 0, result.Output);
        Assert.Empty(proof.Dependencies);
        Assert.Same(source, sourceBinding.Source);
        Assert.Same(restored.Model, sourceBinding.Dependency.Metadata.Model);

        if (fixedGraph)
        {
            Assert.Empty(sourceBinding.Dependency.DomainKey.Properties);
            Assert.Equal(
                7L,
                Assert.Single(sourceBinding.Dependency.DomainKey.Components)
                    .Literal!.Value);

            var privateEntity = restored.Model.FindEntityType(
                GraphConstraintReconciler.ProofEntityName(
                    definition.Identity,
                    null))!;

            Assert.Empty(index.Find(privateEntity)!.DomainBindings);
        }
        else
        {
            Assert.Same(source.GraphKey, sourceBinding.Dependency.DomainKey);
            var ownerBinding = index.Find(proof.OwnerSource!.Metadata)!.DomainBindings.Single();

            Assert.Same(proof.OwnerSource, ownerBinding.Source);
            Assert.Same(proof.OwnerSource.GraphKey, ownerBinding.Dependency.DomainKey);
        }

        if (aliases)
        {
            var nodeAlias = restored.Model.FindEntityType(typeof(GraphHostReadProofMappingTests.BoundSourceNodeAlias))!;
            var ownerAlias = restored.Model.FindEntityType(typeof(GraphHostReadProofMappingTests.BoundScopeAlias))!;
            var nodeAliasBinding = index.Find(nodeAlias)!.DomainBindings.Single();
            var ownerAliasBinding = index.Find(ownerAlias)!.DomainBindings.Single();

            Assert.Same(source, nodeAliasBinding.Source);
            Assert.Same(proof.OwnerSource, ownerAliasBinding.Source);
            Assert.Same(
                nodeAlias.FindProperty(nameof(GraphHostReadProofMappingTests.BoundSourceNodeAlias.ScopeId)),
                nodeAliasBinding.Properties[source.GraphKey!.Properties.Single()
                    .Metadata]);

            Assert.Same(
                ownerAlias.FindProperty(nameof(GraphHostReadProofMappingTests.BoundScopeAlias.Id)),
                ownerAliasBinding.Properties[proof.OwnerSource!.GraphKey!.Properties.Single()
                    .Metadata]);

            Assert.DoesNotContain(
                index.Find(nodeAlias)!.Properties,
                property => property.Metadata
                    == nodeAlias.FindProperty(nameof(GraphHostReadProofMappingTests.BoundSourceNodeAlias.Payload)));
        }

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Restores independent per-binding owner slots through actual generated model identities.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CompileAsync_GeneratedBindingWriteFootprints_KeepIndependentOwnerComponentsSeparate(
        bool aliases
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var ordinary = fixture.Create(model =>
            GraphHostReadProofMappingTests.ConfigureIndependentOwners(model, aliases));

        await using var services = GraphModelParityTests.DesignServices(ordinary);
        using var compiler = new GraphCompilerDriver();
        var files = Generate(ordinary, services);

        // Act
        var result = await compiler.CompileAsync(
            files,
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        await using var restored = fixture.Create(model: ReadModel(result.Load()));
        var index = GraphModelMapping.GetHostProofIndex(restored.Model);
        var entity = restored.Model.FindEntityType(
            aliases
                ? typeof(GraphHostReadProofMappingTests.IndependentOwnerAlias)
                : typeof(GraphHostReadProofMappingTests.IndependentOwner))!;

        var selection = index.Find(entity)!;
        var first = selection.DomainBindings.Single(binding =>
            binding.Definition.AccessType == typeof(GraphHostReadProofMappingTests.FirstOwnerGraph));

        var second = selection.DomainBindings.Single(binding =>
            binding.Definition.AccessType == typeof(GraphHostReadProofMappingTests.SecondOwnerGraph));

        _ = restored.Graph<GraphHostReadProofMappingTests.FirstOwnerGraph>();
        _ = restored.Graph<GraphHostReadProofMappingTests.SecondOwnerGraph>();

        // Assert
        var v1 = entity.FindProperty(
            aliases
                ? nameof(GraphHostReadProofMappingTests.IndependentOwnerAlias.FirstRevision)
                : nameof(GraphHostReadProofMappingTests.IndependentOwner.V1))!;

        var v2 = entity.FindProperty(
            aliases
                ? nameof(GraphHostReadProofMappingTests.IndependentOwnerAlias.SecondRevision)
                : nameof(GraphHostReadProofMappingTests.IndependentOwner.V2))!;

        Assert.True(result.ExitCode == 0, result.Output);
        Assert.Contains(v1, first.SelectedWriteProperties);
        Assert.DoesNotContain(v2, first.SelectedWriteProperties);
        Assert.Contains(v2, second.SelectedWriteProperties);
        Assert.DoesNotContain(v1, second.SelectedWriteProperties);
        Assert.All(
            first.SelectedWriteProperties,
            property => Assert.Same(restored.Model, property.DeclaringType.Model));

        Assert.Contains(selection.Properties, property => property.Metadata == v1);
        Assert.Contains(selection.Properties, property => property.Metadata == v2);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Preserves native creation permissions through generated UseModel with and without proofs.</summary>
    [Theory]
    [InlineData("literal", false)]
    [InlineData("literal", true)]
    [InlineData("sql", false)]
    [InlineData("sql", true)]
    [InlineData("identity", false)]
    [InlineData("identity", true)]
    [InlineData("client-guid", false)]
    [InlineData("hilo", false)]
    [InlineData("custom-on-add", false)]
    [InlineData("computed", false)]
    [InlineData("ignored", false)]
    [InlineData("required", false)]
    [InlineData("nullable", false)]
    [InlineData("tph", false)]
    public async Task CompileAsync_GeneratedNativeCreation_RetainsIndependentFactsAndPermissions(
        string mode,
        bool proofs
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var ordinary = fixture.Create(model => GraphHostReadProofMappingTests.ConfigureCreation(
            model,
            mode,
            proofs));

        await using var services = GraphModelParityTests.DesignServices(ordinary);
        using var compiler = new GraphCompilerDriver();
        var expected = GraphModelMapping.Get(ordinary.Model, typeof(GraphHostReadProofMappingTests.CreationGraph));
        var files = Generate(ordinary, services);

        // Act
        var result = await compiler.CompileAsync(
            files,
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        await using var restored = fixture.Create(model: ReadModel(result.Load()));
        var actual = GraphModelMapping.Get(restored.Model, typeof(GraphHostReadProofMappingTests.CreationGraph));
        var manifest = (string)restored.Model.FindAnnotation(GraphManifest.AnnotationName)!.Value!;
        using var document = JsonDocument.Parse(manifest);
        var version = document
            .RootElement[0]
            .GetInt32();

        var before = expected
            .Sources
            .SelectMany(source => source.CreationProperties.Select(property =>
                (source.Path, property.Property.Name, property.ValueSource,
                    property.CanOmitForNativeInsert, property.CanAssignForNativeInsert)))
            .ToArray();

        var after = actual
            .Sources
            .SelectMany(source => source.CreationProperties.Select(property =>
                (source.Path, property.Property.Name, property.ValueSource,
                    property.CanOmitForNativeInsert, property.CanAssignForNativeInsert)))
            .ToArray();

        // Assert
        Assert.True(result.ExitCode == 0, result.Output);
        Assert.Equal(before, after);
        Assert.Equal(expected.StorageShape, actual.StorageShape);
        Assert.Equal(proofs, actual.HostReadProofs.Count > 0);
        Assert.All(
            actual.Sources.SelectMany(source => source.CreationProperties),
            property =>
                Assert.Same(restored.Model, property.Property.Metadata.DeclaringType.Model));

        Assert.Equal(GraphManifest.Version, version);
        Assert.Equal(
            expected
                .Sources
                .SelectMany(source => source.CreationProperties)
                .Select(property => property.NativeCreation),
            actual
                .Sources
                .SelectMany(source => source.CreationProperties)
                .Select(property => property.NativeCreation));

        if (mode is "tph")
        {
            var source = actual.Sources.Single(item => item.Metadata.ClrType
                == typeof(GraphHostReadProofMappingTests.DerivedCreationNode));

            var discriminator = source.Metadata.FindDiscriminatorProperty()!;
            var creation = source.CreationProperties.Single(item => item.Property.Metadata == discriminator);
            Assert.Equal("leaf", source.Metadata.GetDiscriminatorValue());
            Assert.Equal("NodeKind", discriminator.Name);
            Assert.Contains(creation.Property.NativeFacts, fact => fact.ColumnName == "NodeKind");
            Assert.Contains(discriminator, GraphModelFactSelection.SelectedProperties(source));
        }

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
