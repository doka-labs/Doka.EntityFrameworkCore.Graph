namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostReadProofCompiledModelTests
{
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

        await using var ordinary = fixture.Create(model => ConfigurePrivateStorageVariant(
            model,
            variant,
            policy,

            // WHY: Model initialization invokes this configuration while its context and the outer provider are still
            // alive.
            // ReSharper disable once AccessToDisposedClosure
            provider.GetService<ITypeMappingSource>()));

        var access = PrivateStorageVariantAccess(variant);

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

        CorruptPrivateManifest(
            variant,
            root,
            definition,
            facts,
            selected,
            entity,
            expected.Identity);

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

    private static void ConfigurePrivateStorageVariant(
        ModelBuilder model,
        string variant,
        IGraphProviderModelPolicy policy,
        ITypeMappingSource typeMappingSource
    )
    {
        if (variant.StartsWith("auxiliary-", StringComparison.Ordinal))
        {
            ConfigureStandalonePrivate(model, "auxiliary", policy, typeMappingSource);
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
                typeMappingSource);
        }
    }

    private static Type PrivateStorageVariantAccess(
        string variant
    )
    {
        return variant switch
        {
            _ when variant.StartsWith("auxiliary-", StringComparison.Ordinal) => typeof(FeatureGraph),
            "unused-coverage-checks" => typeof(GraphHostReadProofMappingTests.CoverageGraph),
            "unused-adjacency-checks" => typeof(BasicGraph),
            _ => typeof(RetainedPrivateGraph),
        };
    }

    private static void CorruptPrivateManifest(
        string variant,
        JsonNode root,
        JsonNode definition,
        JsonArray facts,
        JsonNode selected,
        string entity,
        string identity
    )
    {
        switch (variant)
        {
            case "missing-storage":
                definition[17] = null;
                break;
            case "missing-check-owner":
                facts.Remove(selected);
                break;
            case "foreign-check-owner":
                facts.Add(new JsonArray("foreign-private-owner", new JsonArray()));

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
                    .Single(item => item![1]!.GetValue<string>() == typeof(FeatureWindow).FullName)![4] = null;

                break;
            case "auxiliary-missing-owner-role":
                var roles = definition[12]!
                    .AsArray()
                    .Single(item => item![1]!.GetValue<string>() == typeof(FeatureWindow).FullName)![11]!.AsArray();

                roles.Remove(roles.Single(role => role![0]!.GetValue<int>() == (int)GraphRoleKind.WindowNodeOwner));
                break;
            case "private-anchor-nonaddress":
                var edge = definition[12]!
                    .AsArray()
                    .Single(item => item![1]!.GetValue<string>() == typeof(RetainedPrivateEdge).FullName)!;

                var literal = edge[6]![2]!
                    .AsArray()
                    .Single(item => item![3]!.GetValue<string>() == "v")!;

                literal[6]![7] = new JsonArray(entity, "PrivateVersion");
                break;
            case "private-anchor-wrong-table":
                var wrongTable = definition[12]!
                    .AsArray()
                    .Single(item => item![1]!.GetValue<string>() == typeof(RetainedPrivateEdge).FullName)!;

                wrongTable[6]![2]!
                        .AsArray()
                        .Single(item => item![3]!.GetValue<string>() == "v")![6]![7] =
                    new JsonArray(entity, "OwnerAddress0");

                wrongTable[12]![0] = "ForeignPrivateTable";
                break;
            case "private-anchor-wrong-origin":
                var source = definition[12]!
                    .AsArray()
                    .Single(item => item![1]!.GetValue<string>() == typeof(RetainedPrivateEdge).FullName)!;

                var graphLiteral = source[5]![2]!
                    .AsArray()
                    .Single(item => item![3]!.GetValue<string>() == "v")!;

                // WHY: This is a real declared PK coordinate with the same long native mapping,
                // but it belongs to graph identity instead of this source's literal tenant origin.
                graphLiteral[6]![7] = new JsonArray(
                    GraphConstraintReconciler.ProofEntityName(identity, null),
                    "GraphAddress0");

                break;
            default:
                selected[1]!
                    .AsArray()
                    .Add("1 = 0");

                break;
        }
    }
}
