namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostReadProofCompiledModelTests
{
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
            item => Assert.Contains(selection.DomainBindings, binding => ReferenceEquals(binding.Dependency, item)));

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
        await using var ordinary = fixture.Create(model => ConfigureCoverageVariant(model, variant));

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

        TamperCoverage(variant, root, definition, coverage, proof, dependency);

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

    private static void ConfigureCoverageVariant(
        ModelBuilder model,
        string variant
    )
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
    }

    private static void TamperCoverage(
        string variant,
        JsonNode root,
        JsonNode definition,
        JsonNode coverage,
        JsonNode proof,
        JsonNode dependency
    )
    {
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
}
