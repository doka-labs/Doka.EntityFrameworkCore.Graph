namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Compiles real native generated models and validates closed coverage before typed graph access.</summary>
public sealed class GraphHostReadProofCompiledModelTests
{
    // WHY: These finite name/key inputs are only read or copied; reuse their arrays across cases.
    private static readonly string[] s_namesEndpointIntegrityValidGraphExistsReachableSourceExistsTargetExists =
    [
        "EndpointIntegrityValid", "GraphExists", "Reachable", "SourceExists", "TargetExists",
    ];

    private static readonly string[] s_namesG0G1K0OperationIdSequence = ["G0", "G1", "K0", "OperationId", "Sequence"];

    private static readonly string[] s_namesL0ObservedInputMatch0ObservedInputMatch1P0P1P2P3Sequence =
    [
        "L0", "ObservedInputMatch0", "ObservedInputMatch1", "P0", "P1", "P2", "P3", "Sequence",
    ];

    /// <summary>Preserves actual owner/source/domain identities through generated UseModel publication.</summary>
    [Theory]
    [InlineData("host", false)]
    [InlineData("mixed", false)]
    [InlineData("mixed-global", false)]
    [InlineData("mixed-global-reverse", false)]
    [InlineData("private-split", false)]
    [InlineData("private", false)]
    [InlineData("fixed", false)]
    [InlineData("fixed-value-object", false)]
    [InlineData("multi-domain", false)]
    [InlineData("host", true)]
    public async Task CompileAsync_GeneratedModel_PublishesTheSameFiniteCoverageBeforeGraphAccess(
        string mode,
        bool adjacency
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var ordinary = fixture.Create(model =>
        {
            if (mode is "multi-domain")
            {
                GraphHostReadProofMappingTests.ConfigureMultiDomain(model);
            }
            else if (mode is "fixed-value-object")
            {
                GraphHostReadProofMappingTests.ConfigureFixedValue(model);
            }
            else
            {
                GraphHostReadProofMappingTests.Configure(model, mode, adjacency);
            }
        });

        await using var services = GraphModelParityTests.DesignServices(ordinary);
        using var compiler = new GraphCompilerDriver();
        var expected = Assert.Single(
            GraphModelMapping.GetHostProofIndex(ordinary.Model)
                .Definitions);

        var files = Generate(ordinary, services);

        // Act
        var result = await compiler.CompileAsync(
            files,
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        await using var restored = fixture.Create(model: ReadModel(result.Load()));
        var index = GraphModelMapping.GetHostProofIndex(restored.Model);
        var actual = Assert.Single(index.Definitions);
        var proof = Assert.Single(actual.HostReadProofs);
        var dependency = proof.Dependencies[0];
        var selection = index.Find(dependency.Metadata)!;
        _ = mode is "fixed-value-object"
            ? (object)restored.Graph<GraphHostReadProofMappingTests.FixedValueCoverageGraph>()
            : restored.Graph<GraphHostReadProofMappingTests.CoverageGraph>();

        // Assert
        Assert.True(result.ExitCode == 0, result.Output);
        Assert.Equal(expected.HostReadProofs[0].Name, proof.Name);
        Assert.Equal(expected.HostReadProofs[0].OwnerPath, proof.OwnerPath);
        Assert.Equal(expected.HostReadProofs[0].PrivateOwner, proof.PrivateOwner);
        Assert.Equal(expected.HostReadProofs[0].VersionOwner!.SourcePath, proof.VersionOwner!.SourcePath);
        Assert.Equal(expected.HostReadProofs[0].VersionOwner!.PrivateProofs, proof.VersionOwner.PrivateProofs);
        Assert.Equal(expected.HostReadProofs[0].IncarnationOwner!.SourcePath, proof.IncarnationOwner!.SourcePath);
        Assert.Equal(expected.HostReadProofs[0].IncarnationOwner!.PrivateProofs, proof.IncarnationOwner.PrivateProofs);
        Assert.Same(
            proof.OwnerSource?.Roles.FirstOrDefault(role => role.Kind is GraphRoleKind.Version),
            proof.HostVersion);

        Assert.Same(
            proof.OwnerSource?.Roles.FirstOrDefault(role => role.Kind is GraphRoleKind.Incarnation),
            proof.HostIncarnation);

        Assert.Equal(expected.HostReadProofs[0].SourcePaths, proof.SourcePaths);
        Assert.Equal(expected.StorageShape, actual.StorageShape);
        Assert.Same(restored.Model, dependency.Metadata.Model);
        Assert.Equal(expected.HostReadProofs[0].Dependencies.Count, proof.Dependencies.Count);
        Assert.Equal(proof.Dependencies.Count, selection.DomainBindings.Count);
        Assert.All(
            proof.Dependencies,
            item => Assert.Contains(
                selection.DomainBindings,
                binding => ReferenceEquals(binding.Dependency, item)));

        Assert.All(
            dependency.DomainKey.Properties,
            property => Assert.Same(restored.Model, property.Metadata.DeclaringType.Model));

        Assert.Same(actual, GraphModelMapping.Get(restored.Model, actual.AccessType));
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Rejects omitted, duplicate, foreign or altered coverage fields in actual generated models.</summary>
    [Theory]
    [InlineData("record-version")]
    [InlineData("extra-field")]
    [InlineData("missing-source")]
    [InlineData("duplicate-source")]
    [InlineData("foreign-owner")]
    [InlineData("missing-dependency")]
    [InlineData("missing-write-slot")]
    [InlineData("foreign-domain-slot")]
    [InlineData("legacy-shape")]
    [InlineData("native-column")]
    [InlineData("whole-record")]
    [InlineData("legacy-downgrade")]
    public async Task CompileAsync_TamperedGeneratedCoverage_IsRejectedBeforeIndexPublication(
        string variant
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var ordinary = fixture.Create(model =>
        {
            GraphHostReadProofMappingTests.Configure(model);

            if (variant is "whole-record")
            {
                model.HasGraph<SecondCoverageGraph>(graph =>
                {
                    graph.IsDirected();
                    graph.Instances<GraphHostReadProofMappingTests.CoverageScope>(instance => instance
                        .HasGraphKey(row => row.Id)
                        .HasVersion(row => row.Revision)
                        .HasIncarnation(row => row.Incarnation));

                    graph.HostNodes<GraphHostReadProofMappingTests.CoverageNode>(node => node
                        .HasGraphKey(row => row.ScopeId)
                        .HasNodeKey(row => row.Id));

                    graph.HasHostReadProof<long>(
                        "secondary",
                        proof => proof
                            .FromInstance<GraphHostReadProofMappingTests.CoverageScope>()
                            .HostNodes<GraphHostReadProofMappingTests.CoverageNode>()
                            .Dependency<GraphHostReadProofMappingTests.CoverageRule>(row => row.ScopeId));
                });
            }
        });

        await using var services = GraphModelParityTests.DesignServices(ordinary);
        using var compiler = new GraphCompilerDriver();
        var files = Generate(ordinary, services);
        var design = ordinary.GetService<IDesignTimeModel>()
            .Model;

        var manifest = (string)design.FindAnnotation(GraphManifest.AnnotationName)!.Value!;
        var root = JsonNode.Parse(manifest)!;
        var definition = root[1]![0]!;
        var coverage = definition[16]!;
        var proof = coverage[1]![0]!;
        var dependency = proof[5]![0]!;

        switch (variant)
        {
            case "record-version":
                coverage[0] = 99;
                break;
            case "extra-field":
                proof
                    .AsArray()
                    .Add("foreign");

                break;
            case "missing-source":
                proof[4]!
                    .AsArray()
                    .Clear();

                break;
            case "duplicate-source":
                proof[4]!
                    .AsArray()
                    .Add(proof[4]![0]!.DeepClone());

                break;
            case "foreign-owner":
                proof[2] = proof[4]![0]!.GetValue<string>();
                break;
            case "missing-dependency":
                proof[5]!
                    .AsArray()
                    .Clear();

                break;
            case "missing-write-slot":
                dependency[3]!
                    .AsArray()
                    .RemoveAt(0);

                break;
            case "foreign-domain-slot":
                dependency[1]![1]![1]![0] = definition[12]![0]![5]![1]![1]![0]!.DeepClone();
                break;
            case "legacy-shape":
                coverage[2]![0] = 1;
                break;
            case "native-column":
                var entity = dependency[0]!.GetValue<string>();
                var fact = definition[10]![2]!
                    .AsArray()
                    .First(item => item![0]!.GetValue<string>() == entity)!;

                fact[5] = "forged-native-type";
                break;
            case "whole-record":
                definition[16] = null;
                break;
            case "legacy-downgrade":
                root[0] = 3;
                definition
                    .AsArray()
                    .RemoveAt(16);

                break;
        }

        var helper = services.GetRequiredService<ICSharpHelper>();
        var originalLiteral = helper.Literal(manifest);
        var changedLiteral = helper.Literal(root.ToJsonString());
        var altered = files.ToDictionary(
            pair => pair.Key,
            pair => pair.Value.Replace(originalLiteral, changedLiteral, StringComparison.Ordinal));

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
        Assert.True(result.ExitCode == 0, result.Output);
        Assert.IsType<GraphMappingException>(failure);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>
    /// Proves that dependency-native physical drift is reconciled against the actual generated model.
    /// </summary>
    [Fact]
    public async Task CompileAsync_ChangedGeneratedDependencyColumn_CannotMatchTheCapturedStorageDescription()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var ordinary = fixture.Create(model => GraphHostReadProofMappingTests.Configure(model));
        await using var services = GraphModelParityTests.DesignServices(ordinary);
        using var compiler = new GraphCompilerDriver();
        var files = Generate(ordinary, services);
        var replacements = 0;
        var altered = files.ToDictionary(
            pair => pair.Key,
            pair =>
            {
                if (!pair.Key.Contains("CoverageRule", StringComparison.Ordinal))
                {
                    return pair.Value;
                }

                const string before = "maxLength: 64";
                replacements += pair.Value.Contains(before, StringComparison.Ordinal)
                    ? 1
                    : 0;

                return pair.Value.Replace(before, "maxLength: 63", StringComparison.Ordinal);
            });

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
        Assert.Equal(1, replacements);
        Assert.True(result.ExitCode == 0, result.Output);
        Assert.IsType<GraphMappingException>(failure);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Rejects a mapped domain constant that differs from the definition's existing fixed value.</summary>
    [Fact]
    public async Task CompileAsync_GeneratedFixedMappedDomain_CannotSubstituteAnUnrelatedCanonicalValue()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var ordinary = fixture.Create(GraphHostReadProofMappingTests.ConfigureFixedValue);
        await using var services = GraphModelParityTests.DesignServices(ordinary);
        using var compiler = new GraphCompilerDriver();
        var files = Generate(ordinary, services);
        var manifest = (string)ordinary
            .GetService<IDesignTimeModel>()
            .Model
            .FindAnnotation(GraphManifest.AnnotationName)!.Value!;

        var root = JsonNode.Parse(manifest)!;
        var literal = root[1]![0]![16]![1]![0]![5]![0]![1]![2]![0]![5]!;
        var provider = literal[2]![2]!;
        provider[2] = provider[1]!.GetValue<string>() switch
        {
            "guid" or "string" => "44444444-4444-4444-4444-444444444444",
            "bytes" => Convert.ToBase64String(
                Guid
                    .Parse("44444444-4444-4444-4444-444444444444")
                    .ToByteArray()),
            _ => throw new InvalidOperationException(
                "The fixed fixture did not expose its actual Guid provider codec."),
        };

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
        Assert.True(result.ExitCode == 0, result.Output);
        Assert.Equal(
            GraphMappingFailureReason.InvalidManifest,
            Assert.IsType<GraphMappingException>(failure)
                .Reason);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    private static Dictionary<string, string> Generate(
        MappingContext context,
        ServiceProvider services
    )
    {
        var options = new CompiledModelCodeGenerationOptions
        {
            ContextType = typeof(MappingContext),
            ModelNamespace = "GraphAcceptance.HostReadCoverage",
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
        var model = assembly
            .GetTypes()
            .Single(type => typeof(IModel).IsAssignableFrom(type)
                && type.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static) is not null);

        return (IModel)model.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
    }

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

    private static int ReplaceBinaryConstant(
        JsonNode node,
        string before,
        string after
    )
    {
        if (node is not JsonArray array)
        {
            return 0;
        }

        if (array is [JsonValue type, _, _]
            && type.TryGetValue<string>(out var token)
            && token == GraphCompiledModelBindings.TypeToken(typeof(byte[]))
            && array[1] is JsonValue kind
            && kind.TryGetValue<string>(out var tag)
            && tag == "bytes"
            && array[2] is JsonValue value
            && value.TryGetValue<string>(out var content)
            && content == before)
        {
            array[2] = after;

            return 1;
        }

        var replaced = 0;

        // WHY: Traverse the JSON array by index while recursively replacing constants in its children.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < array.Count; index++)
        {
            if (array[index] is { } child)
            {
                replaced += ReplaceBinaryConstant(child, before, after);
            }
        }

        return replaced;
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

    /// <summary>Preserves EF's documented generator restriction instead of inventing compiled global filters.</summary>
    [Fact]
    public void Generate_ActualEfGenerator_RejectsASourceWithAGlobalFilter()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var ordinary = fixture.Create(model =>
        {
            GraphHostReadProofMappingTests.ConfigureSourceBindings(model, sourcePredicate: false);
            model
                .Entity<GraphHostReadProofMappingTests.BoundSourceNode>()
                .HasQueryFilter(row => row.Enabled);
        });

        using var services = GraphModelParityTests.DesignServices(ordinary);

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => Generate(
            ordinary,

            // ReSharper disable once AccessToDisposedClosure
            services));

        // Assert
        Assert.Contains(
            "query filter",
            Assert.IsType<InvalidOperationException>(failure)
                .Message,
            StringComparison.OrdinalIgnoreCase);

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

    /// <summary>Rejects malformed or changed creation permission records before generated model publication.</summary>
    [Theory]
    [InlineData("missing-facts")]
    [InlineData("null-facts")]
    [InlineData("extra-creation-field")]
    [InlineData("extra-fact")]
    [InlineData("missing-fact")]
    [InlineData("illegal-boolean")]
    [InlineData("illegal-save-behavior")]
    [InlineData("changed-server-default")]
    [InlineData("changed-computed")]
    [InlineData("changed-server-identity")]
    [InlineData("changed-save-behavior")]
    [InlineData("missing-destination")]
    [InlineData("duplicate-destination")]
    [InlineData("missing-shape")]
    [InlineData("legacy-shape-format")]
    public async Task CompileAsync_TamperedGeneratedNativeCreation_IsRejectedBeforeTypedAccess(
        string variant
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var ordinary = fixture.Create(model =>
            GraphHostReadProofMappingTests.ConfigureCreation(model, "literal"));

        await using var services = GraphModelParityTests.DesignServices(ordinary);
        using var compiler = new GraphCompilerDriver();
        var files = Generate(ordinary, services);
        var manifest = (string)ordinary
            .GetService<IDesignTimeModel>()
            .Model
            .FindAnnotation(GraphManifest.AnnotationName)!.Value!;

        var root = JsonNode.Parse(manifest)!;
        var definition = root[1]![0]!;
        var source = definition[12]!
            .AsArray()
            .Single(item => item![1]!.GetValue<string>()
                == ordinary.Model.FindEntityType(typeof(GraphHostReadProofMappingTests.CreationNode))!.Name)!;

        var creation = source[13]!.AsArray();
        var item = creation.Single(record => record![0]![1]!.GetValue<string>()
            == nameof(GraphHostReadProofMappingTests.CreationNode.Text))!;

        switch (variant)
        {
            case "missing-facts":
                item
                    .AsArray()
                    .RemoveAt(2);

                break;
            case "null-facts":
                item[2] = null;
                break;
            case "extra-creation-field":
                item
                    .AsArray()
                    .Add(false);

                break;
            case "extra-fact":
                item[2]!
                    .AsArray()
                    .Add(false);

                break;
            case "missing-fact":
                item[2]!
                    .AsArray()
                    .RemoveAt(3);

                break;
            case "illegal-boolean":
                item[2]![0] = "true";
                break;
            case "illegal-save-behavior":
                item[2]![3] = 999;
                break;
            case "changed-server-default":
                item[2]![0] = false;
                break;
            case "changed-computed":
                item[2]![1] = true;
                break;
            case "changed-server-identity":
                item[2]![2] = true;
                break;
            case "changed-save-behavior":
                item[2]![3] = (int)PropertySaveBehavior.Throw;
                break;
            case "missing-destination":
                creation.Remove(item);
                break;
            case "duplicate-destination":
                creation.Add(item.DeepClone());
                break;
            case "missing-shape":
                definition[17] = null;
                break;
            case "legacy-shape-format":
                definition[17]![0] = 1;
                break;
        }

        var helper = services.GetRequiredService<ICSharpHelper>();
        var originalLiteral = helper.Literal(manifest);
        var changedLiteral = helper.Literal(root.ToJsonString());
        var altered = files.ToDictionary(
            pair => pair.Key,
            pair => pair.Value.Replace(originalLiteral, changedLiteral, StringComparison.Ordinal));

        // Act
        var result = await compiler.CompileAsync(
            altered,
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        await using var invalid = fixture.Create(model: ReadModel(result.Load()));
        var failure = Record.Exception(() => GraphModelMapping.Get(

            // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
            // ReSharper disable once AccessToDisposedClosure
            invalid.Model,
            typeof(GraphHostReadProofMappingTests.CreationGraph)));

        // Assert
        Assert.True(result.ExitCode == 0, result.Output);
        Assert.Equal(
            GraphMappingFailureReason.InvalidManifest,
            Assert.IsType<GraphMappingException>(failure)
                .Reason);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Selects creation transport across definitions without coupling it to read-proof selection.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CompileAsync_One_DefaultBearingDefinitionSelectsV5WithoutLosingTheIndependentTrivialDefinition(
        bool proofs
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var ordinary = fixture.Create(model => GraphHostReadProofMappingTests.ConfigureCreation(
            model,
            "literal",
            proofs,
            mixed: true));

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
        var generated = GraphModelMapping.Get(restored.Model, typeof(GraphHostReadProofMappingTests.CreationGraph));
        var trivial = GraphModelMapping.Get(restored.Model, typeof(GraphHostReadProofMappingTests.OtherCreationGraph));
        var index = GraphModelMapping.GetHostProofIndex(restored.Model);
        var manifest = (string)restored.Model.FindAnnotation(GraphManifest.AnnotationName)!.Value!;
        using var document = JsonDocument.Parse(manifest);

        // Assert
        Assert.True(result.ExitCode == 0, result.Output);
        Assert.Equal(
            GraphManifest.Version,
            document
                .RootElement[0]
                .GetInt32());

        Assert.Equal(
            2,
            document
                .RootElement[1]
                .GetArrayLength());

        Assert.Equal(GraphManifest.StorageFormat, generated.StorageShape!.Format);
        Assert.Null(trivial.StorageShape);
        Assert.All(
            trivial.Sources.SelectMany(source => source.CreationProperties),
            property =>
                Assert.NotNull(property.NativeCreation));

        Assert.Equal(
            proofs
                ? 1
                : 0,
            index.Definitions.Count);

        Assert.Equal(proofs, generated.HostReadProofs.Count > 0);
        Assert.Empty(trivial.HostReadProofs);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Rejects selected codec drift in a real generated model with unchanged native representation.</summary>
    [Fact]
    public async Task CompileAsync_ChangedSelectedConverterInAnActualGeneratedModel_CannotMatchTheCompleteStorageShape()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var ordinary = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureBasic(model);
            model.HasGraph<BasicGraph>(graph => graph.Edges<BasicEdge>(edge => edge
                .HasData(new GraphData<EdgeKind>("kind-data"), data => data.Value(row => row.Kind))));
        });

        await using var services = GraphModelParityTests.DesignServices(ordinary);
        using var compiler = new GraphCompilerDriver();
        var files = Generate(ordinary, services);
        var shift = new ValueConverter<EdgeKind, EdgeKind>(
            value => (EdgeKind)((byte)value + 1),
            value => (EdgeKind)((byte)value - 1));

        // Act
        var baselineResult = await compiler.CompileAsync(
            files,
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var changedResult = await compiler.CompileAsync(
            files,
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        await using var baseline = fixture.Create(model: ReadModel(baselineResult.Load()));
        await using var changed = fixture.Create(model: ReadModel(changedResult.Load()));

        // WHY: EF binds runtime model dependencies before its selected type mappings are read;
        // mutate the initialized model before Graph creates or caches any typed binding.
        var changedModel = changed.Model;
        var property = (RuntimeProperty)changedModel.FindEntityType(typeof(BasicEdge))!
            .FindProperty(nameof(BasicEdge.Kind))!;

        var originalMapping = property.GetRelationalTypeMapping();
        property.TypeMapping = originalMapping.WithComposedConverter(shift);
        var changedMapping = property.GetRelationalTypeMapping();
        var originalConverter = originalMapping.Converter!;
        var changedConverter = changedMapping.Converter!;

        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var baselineFailure = Record.Exception(() => GraphModelMapping.Get(baseline.Model, typeof(BasicGraph)));

        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var changedFailure = Record.Exception(() => GraphModelMapping.Get(changed.Model, typeof(BasicGraph)));
        var before = (byte)originalConverter.ConvertToProvider(EdgeKind.Directed)!;
        var after = (byte)changedConverter.ConvertToProvider(EdgeKind.Directed)!;

        // Assert
        Assert.True(baselineResult.ExitCode == 0, baselineResult.Output);
        Assert.True(changedResult.ExitCode == 0, changedResult.Output);
        Assert.Null(baselineFailure);
        Assert.Equal(originalMapping.StoreType, changedMapping.StoreType);
        Assert.Equal(originalConverter.ProviderClrType, changedConverter.ProviderClrType);
        Assert.Equal((byte)0, before);
        Assert.Equal((byte)1, after);
        var mappingFailure = Assert.IsType<GraphMappingException>(changedFailure);
        Assert.Equal(GraphMappingFailureReason.InvalidManifest, mappingFailure.Reason);
        Assert.Contains("mapping or converter", mappingFailure.Message, StringComparison.Ordinal);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Retains private storage without read proofs, adjacency or generated Host values.</summary>
    [Theory]
    [InlineData("source")]
    [InlineData("instance-source")]
    [InlineData("instance")]
    [InlineData("both")]
    [InlineData("family")]
    [InlineData("fixed")]
    [InlineData("auxiliary")]
    [InlineData("host-check")]
    [InlineData("deep")]
    public async Task CompileAsync_StandalonePrivateGeneratedStorage_RetainsTheActualCompleteDocumentAndChecks(
        string mode
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var provider = fixture.Create(MappingDefinitions.ConfigureBasic);
        var policy = provider
            .GetService<IEnumerable<IGraphProviderModelPolicy>>()
            .Single();

        await using var ordinary = fixture.Create(model => ConfigureStandalonePrivate(
            model,
            mode,
            policy,

            // WHY: Model initialization invokes this configuration while its context and the outer provider are still
            // alive.
            // ReSharper disable once AccessToDisposedClosure
            provider.GetService<ITypeMappingSource>()));

        await using var services = GraphModelParityTests.DesignServices(ordinary);
        using var compiler = new GraphCompilerDriver();
        var access = StandalonePrivateAccess(mode);
        var expected = GraphModelMapping.Get(ordinary.Model, access);
        var design = ordinary.GetService<IDesignTimeModel>()
            .Model;

        var names = expected
            .Sources
            .Where(source => source.PrivateProofs is not null)
            .Select(source => GraphConstraintReconciler.ProofEntityName(expected.Identity, source.Path))
            .Concat(
                expected.PrivateInstanceProofs is null
                    ? []
                    : new[] { GraphConstraintReconciler.ProofEntityName(expected.Identity, null) })
            .ToArray();

        var expectedChecks = names.ToDictionary(
            name => name,
            name => design.FindEntityType(name)!
                .GetCheckConstraints()
                .Select(check => check.Sql)
                .Order(StringComparer.Ordinal)
                .ToArray(),
            StringComparer.Ordinal);

        var files = Generate(ordinary, services);

        // Act
        var result = await compiler.CompileAsync(
            files,
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        await using var restored = fixture.Create(model: ReadModel(result.Load()));
        var actual = GraphModelMapping.Get(restored.Model, access);
        var scalarCarrier = mode is "instance-source" or "instance" or "family";
        var ddl = scalarCarrier
            ? ordinary.Database.GenerateCreateScript()
            : null;

        var migration = scalarCarrier
            ? ordinary
                .GetService<IMigrationsModelDiffer>()
                .GetDifferences(null, design.GetRelationalModel())
            : null;

        // Assert
        Assert.True(result.ExitCode == 0, result.Output);
        Assert.Null(expected.Adjacency);
        Assert.Empty(expected.HostReadProofs);
        Assert.False(GraphManifestCodeGenerator.HasNativeCreation(expected));
        Assert.NotNull(actual.StorageShape);
        Assert.Equal(expected.StorageShape, actual.StorageShape);
        Assert.Equal(GraphManifest.StorageFormat, actual.StorageShape.Format);

        if (mode is not ("fixed" or "auxiliary" or "deep"))
        {
            var code = actual
                .Sources
                .Single(source => source.Kind is GraphSourceKind.Edge)
                .Metadata
                .FindProperty(nameof(RetainedPrivateEdge.Code))!;

            Assert.Equal(
                "ALPHA",
                code.GetTypeMapping()
                    .Converter!.ConvertToProvider("alpha"));
        }

        Assert.All(
            expectedChecks,
            entry =>
            {
                var captured = Assert.Single(actual.StorageChecks, check => check.EntityName == entry.Key);

                Assert.Equal(entry.Value, captured.Sql);
                Assert.Null(
                    restored.Model.FindEntityType(entry.Key)!
                        .FindAnnotation(RelationalAnnotationNames.CheckConstraints));
            });

        if (mode is not ("fixed" or "auxiliary" or "deep"))
        {
            Assert.Contains(expectedChecks, entry => entry.Value.Length > 0);
        }

        if (mode is "host-check")
        {
            Assert.Contains(actual.StorageChecks, check => check.Sql.Contains("`GraphAddress0` >= 0"));
            Assert.DoesNotContain(actual.StorageChecks, check => check.Sql.Contains("`Storage` >= 0"));
        }

        if (mode is "deep")
        {
            Assert.True(StorageDocumentDepth(actual.StorageShape.Document) > 64);
        }

        if (scalarCarrier)
        {
            var edge = actual.Sources.Single(source => source.Kind is GraphSourceKind.Edge);
            var literal = edge.Key!.Components.Single(component => component.Literal is not null);
            var carrier = GraphWorksetDescriptor.LiteralAnchor(actual, edge.Key, literal);
            List<string> tables =
            [
                "RetainedPrivateInstances",
                "RetainedPrivateNodes",
                "RetainedPrivateEdges",
                mode is "instance-source"
                    ? "RetainedInstanceProofs"
                    : "RetainedGlobalProofs",
            ];

            if (mode is "family")
            {
                tables.Add("RetainedOtherInstances");
            }

            Assert.NotNull(carrier);
            Assert.Equal(typeof(byte), carrier.ClrType);
            Assert.Equal(
                literal.NativeValue!.ColumnType,
                carrier.GetRelationalTypeMapping()
                    .StoreType);

            var entity = Assert.IsType<IEntityType>(carrier.DeclaringType, exactMatch: false);

            Assert.Null(entity.GetTableName());
            Assert.Null(entity.GetViewName());
            Assert.Null(entity.FindPrimaryKey());
            Assert.Empty(entity.GetKeys());
            Assert.DoesNotContain(entity.Name, ddl!, StringComparison.Ordinal);
            Assert.Equal(
                tables.Order(StringComparer.Ordinal),
                migration!
                    .OfType<CreateTableOperation>()
                    .Select(operation => operation.Name)
                    .Order(StringComparer.Ordinal));

            Assert.Equal(
                s_namesEndpointIntegrityValidGraphExistsReachableSourceExistsTargetExists,
                actual.Workset.Model.FindEntityType(actual.Workset.HeaderEntityName)!
                    .GetProperties()
                    .Select(property => property.Name)
                    .Order(StringComparer.Ordinal));

            Assert.Equal(
                s_namesG0G1K0OperationIdSequence,
                actual.Workset.Model.FindEntityType(actual.Workset.NodeEntityName)!
                    .GetProperties()
                    .Select(property => property.Name)
                    .Order(StringComparer.Ordinal));

            var address = actual.Workset.Model.FindEntityType(
                actual.Workset.AddressEntityName(edge.Metadata.Name))!;

            var origins = new[]
            {
                (nameof(RetainedPrivateEdge.Storage), "L0"),
                (nameof(RetainedPrivateEdge.Code), "P0"),
                (nameof(RetainedPrivateEdge.From), "P1"),
                (nameof(RetainedPrivateEdge.GraphId), "P2"),
                (nameof(RetainedPrivateEdge.To), "P3"),
            };

            Assert.Equal(
                new[] { nameof(RetainedPrivateEdge.Storage) },
                edge.Metadata.FindPrimaryKey()!.Properties.Select(property => property.Name));

            Assert.Equal(
                s_namesL0ObservedInputMatch0ObservedInputMatch1P0P1P2P3Sequence,
                address
                    .GetProperties()
                    .Select(property => property.Name)
                    .Order(StringComparer.Ordinal));

            foreach (var name in new[] { "ObservedInputMatch0", "ObservedInputMatch1" })
            {
                var flag = address.FindProperty(name)!;
                Assert.Equal(typeof(bool), flag.ClrType);
                Assert.False(flag.IsNullable);
                Assert.True(
                    flag.FindAnnotation(GraphWorksetDescriptor.OperationalAnnotationName)
                        ?.Value is true);
            }

            foreach (var (originName, alias) in origins)
            {
                var origin = edge.Metadata.FindProperty(originName)!;
                var field = address.FindProperty(alias)!;
                var originalMapping = origin.GetRelationalTypeMapping();
                var fieldMapping = field.GetRelationalTypeMapping();

                Assert.Equal(origin.ClrType, field.ClrType);
                Assert.Equal(originalMapping.StoreType, fieldMapping.StoreType);
                Assert.True(
                    GraphDeclarationMerge.Equivalent(
                        originalMapping.Converter?.ConvertToProviderExpression,
                        fieldMapping.Converter?.ConvertToProviderExpression));

                Assert.True(
                    GraphDeclarationMerge.Equivalent(
                        originalMapping.Converter?.ConvertFromProviderExpression,
                        fieldMapping.Converter?.ConvertFromProviderExpression));
            }
        }

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    private static Type StandalonePrivateAccess(
        string mode
    ) => mode switch
    {
        "fixed" or "deep" => typeof(FixedGraph),
        "auxiliary" => typeof(FeatureGraph),
        _ => typeof(RetainedPrivateGraph),
    };

    /// <summary>Rejects absent evidence and contradictory copies before private storage is published.</summary>
    [Theory]
    [InlineData("missing-storage")]
    [InlineData("missing-check-owner")]
    [InlineData("foreign-check-owner")]
    [InlineData("duplicate-check-owner")]
    [InlineData("changed-check-sql")]
    [InlineData("legacy-missing-evidence")]
    [InlineData("unused-coverage-checks")]
    [InlineData("unused-adjacency-checks")]
    [InlineData("auxiliary-orphan")]
    [InlineData("auxiliary-missing-owner-role")]
    [InlineData("private-anchor-nonaddress")]
    [InlineData("private-anchor-wrong-table")]
    [InlineData("private-anchor-wrong-origin")]
    public async Task CompileAsync_PrivateGeneratedStorage_RejectsMissingOrInconsistentExpectedFacts(
        string variant
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var provider = fixture.Create(MappingDefinitions.ConfigureBasic);
        var policy = provider
            .GetService<IEnumerable<IGraphProviderModelPolicy>>()
            .Single();

        await using var ordinary = fixture.Create(model =>
        {
            if (variant.StartsWith("auxiliary-", StringComparison.Ordinal))
            {
                // WHY: Model initialization invokes this configuration while its context and the outer provider are
                // still alive.
                // ReSharper disable once AccessToDisposedClosure
                ConfigureStandalonePrivate(model, "auxiliary", policy, provider.GetService<ITypeMappingSource>());
            }
            else if (variant is "unused-coverage-checks")
            {
                GraphHostReadProofMappingTests.Configure(model, "private");
            }
            else if (variant is "unused-adjacency-checks")
            {
                MappingDefinitions.ConfigureBasic(model);
                model.HasGraph<BasicGraph>(graph => graph
                    .PrivateInstanceProofs(proof => proof
                        .Version()
                        .Incarnation()
                        .ToTable("RetainedAdjacencyProofs"))
                    .Adjacency(storage => storage.ToTables("RetainedAdjacency")));
            }
            else
            {
                ConfigureStandalonePrivate(
                    model,
                    variant is "private-anchor-wrong-origin"
                        ? "both"
                        : "source",
                    policy,

                    // WHY: Model initialization invokes this configuration while its context and the outer provider are
                    // still alive.
                    // ReSharper disable once AccessToDisposedClosure
                    provider.GetService<ITypeMappingSource>());
            }
        });

        var access = variant switch
        {
            _ when variant.StartsWith("auxiliary-", StringComparison.Ordinal) => typeof(FeatureGraph),
            "unused-coverage-checks" => typeof(GraphHostReadProofMappingTests.CoverageGraph),
            "unused-adjacency-checks" => typeof(BasicGraph),
            _ => typeof(RetainedPrivateGraph),
        };

        await using var services = GraphModelParityTests.DesignServices(ordinary);
        using var compiler = new GraphCompilerDriver();
        var expected = GraphModelMapping.Get(ordinary.Model, access);
        var files = Generate(ordinary, services);
        var manifest = (string)ordinary
            .GetService<IDesignTimeModel>()
            .Model
            .FindAnnotation(GraphManifest.AnnotationName)!.Value!;

        var root = JsonNode.Parse(manifest)!;
        var definition = root[1]![0]!;
        var ownerPath = expected.PrivateInstanceProofs is null
            ? expected.Sources.First(source => source.PrivateProofs is not null)
                .Path
            : null;

        var entity = GraphConstraintReconciler.ProofEntityName(expected.Identity, ownerPath);
        var facts = (variant switch
        {
            "unused-coverage-checks" => definition[16]![2]![3],
            "unused-adjacency-checks" => definition[15]![4]![5],
            _ => definition[17]![3],
        })!.AsArray();

        var selected = facts.Single(item => item![0]!.GetValue<string>() == entity)!;

        switch (variant)
        {
            case "missing-storage":
                definition[17] = null;
                break;
            case "missing-check-owner":
                facts.Remove(selected);
                break;
            case "foreign-check-owner":
                facts.Add(
                    new JsonArray(
                        "foreign-private-owner",
                        new JsonArray()));

                break;
            case "duplicate-check-owner":
                facts.Add(selected.DeepClone());
                break;
            case "legacy-missing-evidence":
                DowngradePrivateManifest(root, 3);
                break;
            case "auxiliary-orphan":
                definition[12]!
                    .AsArray()
                    .Single(item => item![1]!.GetValue<string>()
                        == typeof(FeatureWindow).FullName)![4] = null;

                break;
            case "auxiliary-missing-owner-role":
                var roles = definition[12]!
                    .AsArray()
                    .Single(item => item![1]!.GetValue<string>()
                        == typeof(FeatureWindow).FullName)![11]!.AsArray();

                roles.Remove(roles.Single(role => role![0]!.GetValue<int>() == (int)GraphRoleKind.WindowNodeOwner));
                break;
            case "private-anchor-nonaddress":
                var edge = definition[12]!
                    .AsArray()
                    .Single(item => item![1]!.GetValue<string>()
                        == typeof(RetainedPrivateEdge).FullName)!;

                var literal = edge[6]![2]!
                    .AsArray()
                    .Single(item => item![3]!.GetValue<string>() == "v")!;

                literal[6]![7] = new JsonArray(entity, "PrivateVersion");
                break;
            case "private-anchor-wrong-table":
                var wrongTable = definition[12]!
                    .AsArray()
                    .Single(item => item![1]!.GetValue<string>()
                        == typeof(RetainedPrivateEdge).FullName)!;

                wrongTable[6]![2]!
                        .AsArray()
                        .Single(item => item![3]!.GetValue<string>() == "v")![6]![7]
                    = new JsonArray(entity, "OwnerAddress0");

                wrongTable[12]![0] = "ForeignPrivateTable";
                break;
            case "private-anchor-wrong-origin":
                var source = definition[12]!
                    .AsArray()
                    .Single(item => item![1]!.GetValue<string>()
                        == typeof(RetainedPrivateEdge).FullName)!;

                var graphLiteral = source[5]![2]!
                    .AsArray()
                    .Single(item => item![3]!.GetValue<string>() == "v")!;

                // WHY: This is a real declared PK coordinate with the same long native mapping,
                // but it belongs to graph identity instead of this source's literal tenant origin.
                graphLiteral[6]![7] = new JsonArray(
                    GraphConstraintReconciler.ProofEntityName(expected.Identity, null),
                    "GraphAddress0");

                break;
            default:
                selected[1]!
                    .AsArray()
                    .Add("1 = 0");

                break;
        }

        var altered = RewritePrivateManifest(files, services, manifest, root);

        // Act
        var result = await compiler.CompileAsync(
            altered,
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        await using var restored = fixture.Create(model: ReadModel(result.Load()));

        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => GraphModelMapping.Get(restored.Model, access));

        // Assert
        Assert.True(result.ExitCode == 0, result.Output);
        var rejected = Assert.IsType<GraphMappingException>(failure);

        Assert.Equal(GraphMappingFailureReason.InvalidManifest, rejected.Reason);

        if (variant is "legacy-missing-evidence")
        {
            Assert.Contains("version", rejected.Message, StringComparison.Ordinal);
        }

        if (variant.StartsWith("private-anchor-", StringComparison.Ordinal))
        {
            Assert.Contains(
                variant is "private-anchor-wrong-origin"
                    ? "exact declared address origin"
                    : "declared address coordinate",
                rejected.Message,
                StringComparison.Ordinal);
        }

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Rejects obsolete versions after the current private-storage binding is proven complete.</summary>
    [Theory]
    [InlineData("adjacency", 3)]
    [InlineData("coverage", 4)]
    public async Task CompileAsync_PreviousPrivateManifestVersions_AreRejectedAfterCurrentBindingBaseline(
        string mode,
        int version
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var ordinary = fixture.Create(model =>
        {
            if (mode is "coverage")
            {
                GraphHostReadProofMappingTests.Configure(model, "private");
            }
            else
            {
                MappingDefinitions.ConfigureFixed(model);
                model.HasGraph<FixedGraph>(graph => graph.Adjacency(storage => storage.ToTables("LegacyPrivateAdj")));
            }
        });

        var access = mode is "coverage"
            ? typeof(GraphHostReadProofMappingTests.CoverageGraph)
            : typeof(FixedGraph);

        await using var services = GraphModelParityTests.DesignServices(ordinary);
        using var compiler = new GraphCompilerDriver();
        var expected = GraphModelMapping.Get(ordinary.Model, access);
        var files = Generate(ordinary, services);
        var baselineResult = await compiler.CompileAsync(
            files,
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        await using var baseline = fixture.Create(model: ReadModel(baselineResult.Load()));
        var current = GraphModelMapping.Get(baseline.Model, access);
        var manifest = (string)ordinary
            .GetService<IDesignTimeModel>()
            .Model
            .FindAnnotation(GraphManifest.AnnotationName)!.Value!;

        var root = JsonNode.Parse(manifest)!;
        DowngradePrivateManifest(root, version);
        var altered = RewritePrivateManifest(files, services, manifest, root);

        // Act
        var result = await compiler.CompileAsync(
            altered,
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        await using var restored = fixture.Create(model: ReadModel(result.Load()));

        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => GraphModelMapping.Get(restored.Model, access));

        // Assert
        Assert.True(baselineResult.ExitCode == 0, baselineResult.Output);
        Assert.True(result.ExitCode == 0, result.Output);
        Assert.False(GraphManifestCodeGenerator.HasNativeCreation(expected));
        Assert.NotNull(current.StorageShape);
        Assert.Equal(expected.StorageShape, current.StorageShape);
        Assert.Equal(
            expected.StorageChecks.Select(check => check.EntityName),
            current.StorageChecks.Select(check => check.EntityName));

        Assert.All(
            expected.StorageChecks,
            check => Assert.Equal(
                check.Sql,
                current.StorageChecks.Single(candidate => candidate.EntityName == check.EntityName)
                    .Sql));

        var rejected = Assert.IsType<GraphMappingException>(failure);
        Assert.Equal(GraphMappingFailureReason.InvalidManifest, rejected.Reason);
        Assert.Contains("version", rejected.Message, StringComparison.Ordinal);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    private static Dictionary<string, string> RewritePrivateManifest(
        Dictionary<string, string> files,
        ServiceProvider services,
        string manifest,
        JsonNode root
    )
    {
        var helper = services.GetRequiredService<ICSharpHelper>();
        var original = helper.Literal(manifest);
        var changed = helper.Literal(root.ToJsonString());

        return files.ToDictionary(
            pair => pair.Key,
            pair => pair.Value.Replace(original, changed, StringComparison.Ordinal));
    }

    /// <summary>Protects a standalone carrier even when no other feature retains a storage document.</summary>
    [Fact]
    public async Task CompileAsync_LiteralCarrierWithoutPrivateProofs_RetainsCompleteNativeBindingIntegrity()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var provider = fixture.Create(MappingDefinitions.ConfigureBasic);
        var policy = provider
            .GetService<IEnumerable<IGraphProviderModelPolicy>>()
            .Single();

        await using var ordinary = fixture.Create(model => ConfigureStandalonePrivate(
            model,
            "carrier-only",
            policy,

            // WHY: Model initialization invokes this configuration while its context and the outer provider are still
            // alive.
            // ReSharper disable once AccessToDisposedClosure
            provider.GetService<ITypeMappingSource>()));

        await using var services = GraphModelParityTests.DesignServices(ordinary);
        using var compiler = new GraphCompilerDriver();
        var expected = GraphModelMapping.Get(ordinary.Model, typeof(RetainedPrivateGraph));
        var files = Generate(ordinary, services);

        // Act
        var result = await compiler.CompileAsync(
            files,
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        await using var restored = fixture.Create(model: ReadModel(result.Load()));
        var actual = GraphModelMapping.Get(restored.Model, typeof(RetainedPrivateGraph));

        // Assert
        Assert.True(result.ExitCode == 0, result.Output);
        Assert.False(GraphManifestCodeGenerator.HasNativeCreation(expected));
        Assert.False(GraphManifestCodeGenerator.HasPrivateProofs(expected));
        Assert.Empty(expected.HostReadProofs);
        Assert.Null(expected.Adjacency);
        Assert.True(GraphManifestCodeGenerator.HasLiteralCarriers(actual));
        Assert.NotNull(actual.StorageShape);
        Assert.Equal(expected.StorageShape, actual.StorageShape);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Rejects a real same-type/store parameter-codec change before the first typed Graph binding.</summary>
    [Fact]
    public async Task CompileAsync_ChangedActualLiteralCarrierCodec_CannotMatchTheCompleteStorageDocument()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var provider = fixture.Create(MappingDefinitions.ConfigureBasic);
        var policy = provider
            .GetService<IEnumerable<IGraphProviderModelPolicy>>()
            .Single();

        await using var ordinary = fixture.Create(model => ConfigureStandalonePrivate(
            model,
            "carrier-only",
            policy,

            // WHY: Model initialization invokes this configuration while its context and the outer provider are still
            // alive.
            // ReSharper disable once AccessToDisposedClosure
            provider.GetService<ITypeMappingSource>()));

        await using var services = GraphModelParityTests.DesignServices(ordinary);
        using var compiler = new GraphCompilerDriver();
        var files = Generate(ordinary, services);
        var manifest = (string)ordinary
            .GetService<IDesignTimeModel>()
            .Model
            .FindAnnotation(GraphManifest.AnnotationName)!.Value!;

        var root = JsonNode.Parse(manifest)!;
        var source = root[1]![0]![12]!
            .AsArray()
            .Single(item => item![1]!.GetValue<string>()
                == typeof(RetainedPrivateEdge).FullName)!;

        var anchor = source[6]![2]!
            .AsArray()
            .Single(item => item![3]!.GetValue<string>() == "v")![6]![7]!;

        var shift = new ValueConverter<byte, byte>(value => (byte)(value + 1), value => (byte)(value - 1));

        // Act
        var baselineResult = await compiler.CompileAsync(
            files,
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var changedResult = await compiler.CompileAsync(
            files,
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        await using var baseline = fixture.Create(model: ReadModel(baselineResult.Load()));
        await using var changed = fixture.Create(model: ReadModel(changedResult.Load()));

        // WHY: Runtime mapping dependencies must be initialized before mutation, while Graph's
        // own binding/cache must still be absent for this real converter-drift counterexample.
        var model = changed.Model;
        var property = (RuntimeProperty)model.FindEntityType(anchor[0]!.GetValue<string>())!
            .FindProperty(anchor[1]!.GetValue<string>())!;

        var original = property.GetRelationalTypeMapping();
        property.TypeMapping = original.WithComposedConverter(shift);
        var mapping = property.GetRelationalTypeMapping();
        var baselineFailure = Record.Exception(() =>

            // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
            // ReSharper disable once AccessToDisposedClosure
            GraphModelMapping.Get(baseline.Model, typeof(RetainedPrivateGraph)));

        var changedFailure = Record.Exception(() => GraphModelMapping.Get(model, typeof(RetainedPrivateGraph)));

        // Assert
        Assert.True(baselineResult.ExitCode == 0, baselineResult.Output);
        Assert.True(changedResult.ExitCode == 0, changedResult.Output);
        Assert.Null(baselineFailure);
        Assert.Equal(original.StoreType, mapping.StoreType);
        Assert.Equal(original.ClrType, mapping.Converter!.ProviderClrType);
        Assert.Equal((byte)6, mapping.Converter.ConvertToProvider((byte)5));
        var rejected = Assert.IsType<GraphMappingException>(changedFailure);

        Assert.Equal(GraphMappingFailureReason.InvalidManifest, rejected.Reason);
        Assert.Contains("complete storage", rejected.Message, StringComparison.Ordinal);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Compiles actual finite Address metadata without installing query-only schema objects.</summary>
    [Theory]
    [InlineData("scalar")]
    [InlineData("optional")]
    [InlineData("required")]
    [InlineData("tph")]
    [InlineData("feature-scoped")]
    [InlineData("feature-inherited")]
    [InlineData("legacy-narrow")]
    [InlineData("legacy-full")]
    [InlineData("literal-codec")]
    public async Task CompileAsync_FiniteAddressCarriers_PreserveRuntimeGeneratedCodecNullAndSchemaParity(
        string mode
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        await using var ordinary = fixture.Create(
            model => ConfigureAddressModel(model, mode),
            conventions:
            mode.StartsWith("legacy", StringComparison.Ordinal)
                ? GraphAddressCarrierModelTests.ConfigureLegacyConventions
                : null);

        var access = AddressAccess(mode);
        var expected = GraphModelMapping.Get(ordinary.Model, access);
        var design = ordinary.GetService<IDesignTimeModel>()
            .Model;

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
        var actual = GraphModelMapping.Get(restored.Model, access);
        var migration = ordinary
            .GetService<IMigrationsModelDiffer>()
            .GetDifferences(null, design.GetRelationalModel());

        var ddl = ordinary.Database.GenerateCreateScript();

        // Assert
        Assert.True(result.ExitCode == 0, result.Output);
        Assert.Equal(
            ordinary.Model.FindAnnotation(GraphManifest.AnnotationName)!.Value,
            restored.Model.FindAnnotation(GraphManifest.AnnotationName)!.Value);

        Assert.DoesNotContain(
            migration.OfType<CreateTableOperation>(),
            operation => operation.Name.Contains("Address:", StringComparison.Ordinal)
                || operation.Name.StartsWith("Doka.Graph.Workset", StringComparison.Ordinal));

        Assert.DoesNotContain("Doka.Graph.Workset", ddl, StringComparison.Ordinal);

        // WHY: Validate the frozen indexed source descriptors against independently matched expected source paths.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var sourceIndex = 0; sourceIndex < actual.Sources.Count; sourceIndex++)
        {
            var source = actual.Sources[sourceIndex];

            var expectedSource = expected.Sources.Single(candidate => candidate.Path == source.Path);

            if (mode is "legacy-narrow"
                || (mode is "legacy-full" && source.Kind is GraphSourceKind.HostNode))
            {
                Assert.Throws<GraphMappingException>(() => GraphWorksetDescriptor.AddressFields(actual, source));
                continue;
            }

            var fields = GraphWorksetDescriptor.AddressFields(actual, source);
            var previous = GraphWorksetDescriptor.AddressFields(expected, expectedSource);
            Assert.Equal(
                previous.Select(field => (field.Origin.Name, field.Carrier.Name, field.Carrier.ClrType,
                    field.Carrier.IsNullable)),
                fields.Select(field => (field.Origin.Name, field.Carrier.Name, field.Carrier.ClrType,
                    field.Carrier.IsNullable)));

            for (var index = 0; index < fields.Count; index++)
            {
                var field = fields[index];
                var before = previous[index];
                Assert.Equal(before.Carrier.Sentinel, field.Carrier.Sentinel);
                Assert.Equal(
                    before.Carrier.GetRelationalTypeMapping()
                        .StoreType,
                    field.Carrier.GetRelationalTypeMapping()
                        .StoreType);

                if (!mode.StartsWith("legacy", StringComparison.Ordinal))
                {
                    Assert.Equal(field.Origin.Sentinel, field.Carrier.Sentinel);
                }

                Assert.Null(field.Carrier.DeclaringType.ContainingEntityType.GetTableName());
                Assert.Null(field.Carrier.DeclaringType.ContainingEntityType.GetViewName());
            }
        }

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Rejects actual generated metadata drift before its first typed Graph binding.</summary>
    [Theory]
    [InlineData("codec")]
    [InlineData("alias")]
    [InlineData("missing")]
    [InlineData("lift")]
    public async Task Get_GeneratedAddressMetadata_RejectsExactOriginAliasCodecAndLiftDrift(
        string variant
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        var optional = variant is "lift";
        await using var ordinary = fixture.Create(model => ConfigureAddressModel(
            model,
            optional
                ? "optional"
                : "scalar"));

        var access = AddressAccess(
            optional
                ? "optional"
                : "scalar");

        var expected = GraphModelMapping.Get(ordinary.Model, access);
        await using var services = GraphModelParityTests.DesignServices(ordinary);
        using var compiler = new GraphCompilerDriver();
        var files = Generate(ordinary, services);

        if (variant is "missing" or "lift")
        {
            var before = variant is "missing"
                ? "\"P0\""
                : "typeof(int?)";

            var after = variant is "missing"
                ? "\"MissingP0\""
                : "typeof(long?)";

            files = files.ToDictionary(
                file => file.Key,
                file => file.Value.Replace(before, after, StringComparison.Ordinal));
        }

        var result = await compiler.CompileAsync(
            files,
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        await using var restored = fixture.Create(model: ReadModel(result.Load()));
        var runtime = restored.Model;

        if (variant is "codec" or "alias")
        {
            var source = expected.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Edge);
            var carrier = runtime.FindEntityType(expected.Workset.AddressEntityName(source.Metadata.Name))!;

            if (variant is "codec")
            {
                var property = (RuntimeProperty)carrier.FindProperty("L0")!;
                property.TypeMapping = property
                    .GetRelationalTypeMapping()
                    .WithComposedConverter(
                        new ValueConverter<long, long>(value => value + 1, value => value - 1));
            }
            else
            {
                ((RuntimeProperty)carrier.FindProperty("P0")!).AddAnnotation("Relational:ColumnName", "P2");
            }
        }

        // Act
        var failure = Record.Exception(() => GraphModelMapping.Get(runtime, access));

        // Assert
        Assert.True(result.ExitCode == 0, result.Output);
        var rejected = Assert.IsType<GraphMappingException>(failure);
        Assert.Equal(GraphMappingFailureReason.InvalidManifest, rejected.Reason);
        Assert.Contains("address carrier", rejected.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    private static Type AddressAccess(
        string mode
    ) => mode switch
    {
        "optional" or "required" => typeof(GraphAddressCarrierModelTests.OptionalGraph),
        "tph" => typeof(GraphAddressCarrierModelTests.TphGraph),
        "literal-codec" => typeof(GraphAddressCarrierModelTests.LiteralCodecGraph),
        "feature-scoped" or "feature-inherited" => typeof(FeatureGraph),
        _ => typeof(GraphAddressCarrierModelTests.AddressGraph),
    };

    private static void ConfigureAddressModel(
        ModelBuilder model,
        string mode
    )
    {
        if (mode is "optional" or "required")
        {
            GraphAddressCarrierModelTests.ConfigureOptional(model, optional: mode is "optional");
        }
        else if (mode is "tph")
        {
            GraphAddressCarrierModelTests.ConfigureTph(model);
        }
        else if (mode is "literal-codec")
        {
            GraphAddressCarrierModelTests.ConfigureLiteralCodec(model);
        }
        else if (mode is "feature-scoped" or "feature-inherited")
        {
            GraphFeatureOwnerIndexModel.Configure(model, scoped: mode is "feature-scoped");
        }
        else if (mode.StartsWith("legacy", StringComparison.Ordinal))
        {
            GraphAddressCarrierModelTests.ConfigureLegacy(model, completePk: mode is "legacy-full");
        }
        else
        {
            GraphAddressCarrierModelTests.ConfigureScalar(model);
        }
    }

    private static void DowngradePrivateManifest(
        JsonNode root,
        int version
    )
    {
        root[0] = version;

        var definitions = root[1]!.AsArray();

        // WHY: The parent JSON array stays structurally unchanged while legacy fields are removed from its children.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var definitionIndex = 0; definitionIndex < definitions.Count; definitionIndex++)
        {
            var definition = definitions[definitionIndex];

            definition!
                .AsArray()
                .RemoveAt(17);

            if (version is 3)
            {
                definition
                    .AsArray()
                    .RemoveAt(16);
            }

            var sources = definition[12]!.AsArray();

            // WHY: The parent JSON array stays structurally unchanged while legacy fields are removed from its
            // children.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var sourceIndex = 0; sourceIndex < sources.Count; sourceIndex++)
            {
                var source = sources[sourceIndex];

                var creations = source![13]!.AsArray();

                // WHY: The parent JSON array stays structurally unchanged while legacy fields are removed from its
                // children.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var creationIndex = 0; creationIndex < creations.Count; creationIndex++)
                {
                    var creation = creations[creationIndex];

                    // WHY: Legacy profiles used the same trivial destination contract without
                    // the v5 native-creation fact slot; key tuples already use the existing v3 codec.
                    creation!
                        .AsArray()
                        .RemoveAt(2);
                }
            }
        }
    }

    private static void ConfigureStandalonePrivate(
        ModelBuilder model,
        string mode,
        IGraphProviderModelPolicy policy,
        ITypeMappingSource typeMappingSource
    )
    {
        if (mode is "fixed" or "deep")
        {
            MappingDefinitions.ConfigureFixed(model);

            if (mode is "deep")
            {
                var row = Expression.Parameter(typeof(FixedNode), "row");
                Expression body = Expression.Constant(true);

                for (var index = 0; index < 80; index++)
                {
                    body = Expression.AndAlso(
                        body,
                        Expression.GreaterThanOrEqual(
                            Expression.Property(row, nameof(FixedNode.Id)),
                            Expression.Constant(-(long)index)));
                }

                var predicate = Expression.Lambda<Func<FixedNode, bool>>(body, row);
                model.HasGraph<FixedGraph>(graph => graph.Nodes<FixedNode>(node => node.WhereSource(predicate)));
            }

            return;
        }

        if (mode is "auxiliary")
        {
            GraphFeatureOwnerIndexModel.Configure(model, false);
            model
                .Entity<FeatureNode>()
                .Property(row => row.StorageId)
                .ValueGeneratedNever();

            model
                .Entity<FeatureEdge>()
                .Property(row => row.StorageId)
                .ValueGeneratedNever();

            model
                .Entity<FeatureWindow>()
                .Property(row => row.StorageId)
                .ValueGeneratedNever();

            model
                .Entity<FeatureRule>()
                .Property(row => row.StorageId)
                .ValueGeneratedNever();

            model
                .Entity<FeatureExclusion>()
                .Property(row => row.StorageId)
                .ValueGeneratedNever();

            model
                .Entity<FeatureDuration>()
                .Property(row => row.StorageId)
                .ValueGeneratedNever();

            model.HasGraph<FeatureGraph>(graph =>
            {
                graph.Nodes<FeatureNode>(node => node.Validity(validity => validity
                    .MultipleIntervals()
                    .Intervals<FeatureWindow>(window => window.PrivateProofs(proof => proof
                        .Version()
                        .Incarnation()
                        .ToTable("RetainedAuxWindowProofs")))));

                graph.Edges<FeatureEdge>(edge => edge
                    .Durations(
                        FeatureGraph.Travel,
                        duration => duration.Segments<FeatureDuration>(section => section
                            .PrivateProofs(proof => proof
                                .Version()
                                .Incarnation()
                                .ToTable("RetainedAuxDurationProofs"))))
                    .Validity(validity => validity
                        .MultipleIntervals()
                        .Recurring<FeatureRule>(rule => rule
                            .PrivateProofs(proof => proof
                                .Version()
                                .Incarnation()
                                .ToTable("RetainedAuxRuleProofs"))
                            .Exceptions<FeatureExclusion>(exception => exception.PrivateProofs(proof => proof
                                .Version()
                                .Incarnation()
                                .ToTable("RetainedAuxExceptionProofs"))))));
            });

            return;
        }

        model
            .HasCharSet("utf8mb4")
            .UseCollation("utf8mb4_unicode_ci");

        model
            .Entity<RetainedPrivateInstance>()
            .ToTable("RetainedPrivateInstances")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.Tenant,
                row.Id,
            });

        model
            .Entity<RetainedPrivateInstance>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<RetainedPrivateNode>()
            .ToTable("RetainedPrivateNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<RetainedPrivateNode>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<RetainedPrivateEdge>()
            .ToTable("RetainedPrivateEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Storage);

        model
            .Entity<RetainedPrivateEdge>()
            .Property(row => row.Storage)
            .ValueGeneratedNever();

        model
            .Entity<RetainedPrivateEdge>()
            .Property(row => row.Code)
            .HasMaxLength(32)
            .IsRequired()
            .HasConversion(
                new ValueConverter<string, string>(
                    value => value.ToUpperInvariant(),
                    value => value.ToLowerInvariant()));

        var scope = GraphKey.Components(
            (RetainedPrivateScope key) => new
            {
                key.Graph,
                key.Tenant,
            },
            parts => new RetainedPrivateScope(parts.Tenant, parts.Graph));

        var identity = GraphKey.Components(
            (RetainedPrivateOwner key) => new
            {
                key.Kind,
                key.Code,
            },
            parts => new RetainedPrivateOwner(parts.Kind, parts.Code));

        if (mode is "family")
        {
            model
                .Entity<RetainedOtherInstance>()
                .ToTable("RetainedOtherInstances")
                .UseStorageEngine("InnoDB")
                .HasKey(row => new
                {
                    row.Tenant,
                    row.Id,
                });

            model
                .Entity<RetainedOtherInstance>()
                .Property(row => row.Id)
                .ValueGeneratedNever();
        }

        model.HasGraph<RetainedPrivateGraph>(graph =>
        {
            graph
                .HasIdentity("retained-private-storage")
                .IsDirected()
                .IsMultigraph();

            graph.Instances<RetainedPrivateInstance>(instance =>
            {
                instance
                    .HasGraphKey(
                        scope,
                        row => new
                        {
                            Graph = row.Id,
                            Tenant = 3L,
                        })
                    .WhereSource(row => row.Tenant == 3L);

                if (mode is "instance-source")
                {
                    instance.PrivateProofs(proof => proof
                        .Version()
                        .Incarnation()
                        .ToTable("RetainedInstanceProofs"));
                }
            });

            graph.Nodes<RetainedPrivateNode>(node => node
                .HasNodeKey(row => row.Id)
                .HasGraphKey(
                    scope,
                    row => new
                    {
                        Graph = row.GraphId,
                        Tenant = 3L,
                    })
                .WhereSource(row => row.Tenant == 3L));

            graph.Edges<RetainedPrivateEdge>(edge =>
            {
                edge
                    .HasEdgeKey(
                        identity,
                        row => new
                        {
                            Kind = (byte)5,
                            row.Code,
                        })
                    .HasGraphKey(
                        scope,
                        row => new
                        {
                            Graph = row.GraphId,
                            Tenant = 3L,
                        })
                    .HasSource(row => row.From)
                    .HasTarget(row => row.To)
                    .WhereSource(row => row.Tenant == 3L);

                if (mode is "source" or "both" or "host-check")
                {
                    edge.PrivateProofs(proof => proof
                        .Version()
                        .Incarnation()
                        .ToTable("RetainedEdgeProofs"));
                }
            });

            if (mode is "family")
            {
                graph.Instances<RetainedOtherInstance>(instance => instance
                    .HasGraphKey(
                        scope,
                        row => new
                        {
                            Graph = row.Id,
                            Tenant = 4L,
                        })
                    .WhereSource(row => row.Tenant == 4L));
            }

            if (mode is "instance" or "both" or "family" or "host-check")
            {
                graph.PrivateInstanceProofs(proof => proof
                    .Version()
                    .Incarnation()
                    .ToTable("RetainedGlobalProofs"));
            }
        });

        if (mode is "host-check")
        {
            // WHY: A Host can augment an already Graph-owned table before final capture.
            // Reconciliation accepts that exact owner; its CHECK must survive runtime stripping.
            GraphModelCompiler.Reconcile((IConventionModel)model.Model, [policy], typeMappingSource);
            var name = GraphConstraintReconciler.ProofEntityName("retained-private-storage", null);
            model
                .SharedTypeEntity<Dictionary<string, object>>(name)
                .ToTable(
                    "RetainedGlobalProofs",
                    table => table.HasCheckConstraint("HostAdoptedPrivate", "`GraphAddress0` >= 0"));

            model
                .Entity<RetainedPrivateEdge>()
                .ToTable(
                    "RetainedPrivateEdges",
                    table => table.HasCheckConstraint("HostUnrelatedSource", "`Storage` >= 0"));
        }
    }

    private static int StorageDocumentDepth(
        string document
    )
    {
        var reader = new Utf8JsonReader(
            Encoding.UTF8.GetBytes(document),
            new JsonReaderOptions { MaxDepth = 1024 });

        var maximum = 0;

        while (reader.Read())
        {
            maximum = Math.Max(maximum, reader.CurrentDepth);
        }

        return maximum;
    }

    /// <summary>Provides an independently selected record for the mixed-v4 omission control.</summary>
    public sealed class SecondCoverageGraph : GraphAccess<long, long>;

    /// <summary>Declares only native-trivial sources and independent private proof storage.</summary>
    public sealed class RetainedPrivateGraph : GraphAccess<RetainedPrivateScope, int, RetainedPrivateOwner>;

    /// <summary>Preserves both canonical graph-domain coordinates.</summary>
    public readonly record struct RetainedPrivateScope(
        long Tenant,
        long Graph
    );

    /// <summary>Preserves a literal owner kind and the actual converted code.</summary>
    public readonly record struct RetainedPrivateOwner(
        byte Kind,
        string Code
    );

    /// <summary>Supplies one actual instance-family branch.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class RetainedPrivateInstance
    {
        /// <summary>Gets or sets the Host tenant field restricted by source participation.</summary>
        public long Tenant { get; set; }

        /// <summary>Gets or sets the mapped graph coordinate.</summary>
        public long Id { get; set; }
    }

    /// <summary>Supplies a second distinct literal branch of the same canonical graph family.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class RetainedOtherInstance
    {
        /// <summary>Gets or sets the Host tenant field restricted by source participation.</summary>
        public long Tenant { get; set; }

        /// <summary>Gets or sets the mapped graph coordinate.</summary>
        public long Id { get; set; }
    }

    /// <summary>Supplies existing scoped endpoint rows without generated values.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class RetainedPrivateNode
    {
        /// <summary>Gets or sets the complete canonical node identity.</summary>
        public int Id { get; set; }

        /// <summary>Gets or sets the Host tenant field.</summary>
        public long Tenant { get; set; }

        /// <summary>Gets or sets the mapped graph coordinate.</summary>
        public long GraphId { get; set; }
    }

    /// <summary>Supplies native-trivial physical storage and a literal-bearing public edge identity.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class RetainedPrivateEdge
    {
        /// <summary>Gets or sets the actual physical locator.</summary>
        public int Storage { get; set; }

        /// <summary>Gets or sets the Host tenant field.</summary>
        public long Tenant { get; set; }

        /// <summary>Gets or sets the mapped graph coordinate.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the converted owner coordinate.</summary>
        public string Code { get; set; } = string.Empty;

        /// <summary>Gets or sets the source endpoint.</summary>
        public int From { get; set; }

        /// <summary>Gets or sets the target endpoint.</summary>
        public int To { get; set; }
    }
}
