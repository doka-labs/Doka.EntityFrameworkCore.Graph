namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostReadProofCompiledModelTests
{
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
}
