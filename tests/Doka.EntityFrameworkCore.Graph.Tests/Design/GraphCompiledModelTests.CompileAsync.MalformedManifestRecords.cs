namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphCompiledModelTests
{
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

        CorruptManifestRecord(variant, root, definition);

        var helper = services.GetRequiredService<ICSharpHelper>();
        var originalLiteral = helper.Literal(manifest);
        var alteredLiteral = helper.Literal(root.ToJsonString());
        var manifestFiles = generated
            .Where(file => file.Code.Contains(originalLiteral, StringComparison.Ordinal))
            .ToArray();

        var alteredSources = generated.ToDictionary(
            file => file.Path,
            file => file.Code.Replace(originalLiteral, alteredLiteral, StringComparison.Ordinal));

        // Act
        var alteredResult = await compiler.CompileAsync(
            alteredSources,
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: TestContext.Current.CancellationToken);

        await using var altered = fixture.Create(model: ReadGeneratedModel(alteredResult.Load()));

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

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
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

            await using var ordinary = fixture.Create(model => ConfigureKnownIdentityRows(model, firstType));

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
                generated.ToDictionary(file => file.Path, file => file.Code),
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
                .Where(file => file.Code.Contains("\"KnownBeta\"", StringComparison.Ordinal)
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

            var alteredSources = RewriteAmbiguousIdentitySources(
                generated,
                originalLiteral,
                alteredLiteral,
                identityFilePath);

            // Act
            var alteredResult = await compiler.CompileAsync(
                alteredSources,
                [hostResult.AssemblyPath],
                assemblyName: null,
                cancellationToken: TestContext.Current.CancellationToken);

            AmbiguousKnownTypeProbe.Current.Value = secondType;
            var alteredModel = ReadGeneratedModel(alteredResult.Load(firstLoad));
            await using var altered = fixture.Create(model: alteredModel);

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
            AssertAmbiguousClrTypes(firstType, secondType, baselineModel, alpha, beta);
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

    private static void CorruptManifestRecord(
        string variant,
        JsonNode root,
        JsonArray definition
    )
    {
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
                    .Single(source => source![1]!.GetValue<string>() == typeof(BasicNode).FullName)!;

                var mapped = node[6]![1]!;
                mapped[1]![0]![1] = "UnmappedNodeIdentifier";
                break;
            case "unknown-type":
                definition[6] = "AbsentGraphHost:Missing.NodeIdentity";
                break;
        }
    }

    private static void ConfigureKnownIdentityRows(
        ModelBuilder model,
        Type rowType
    )
    {
        MappingDefinitions.ConfigureBasic(model);
        foreach (var name in s_namesKnownAlphaKnownBeta)
        {
            var entity = model.SharedTypeEntity(name, rowType);
            entity
                .ToTable(name)
                .UseStorageEngine("InnoDB");

            entity.HasKey("Id");
            entity
                .Property<long>("Id")
                .ValueGeneratedNever();
        }
    }

    private static Dictionary<string, string> RewriteAmbiguousIdentitySources(
        IReadOnlyCollection<ScaffoldedFile> generated,
        string originalLiteral,
        string alteredLiteral,
        string? identityFilePath
    ) => generated.ToDictionary(
        file => file.Path,
        file =>
        {
            var code = file.Code.Replace(originalLiteral, alteredLiteral, StringComparison.Ordinal);

            return file.Path == identityFilePath
                ? KnownMappedRowType()
                    .Replace(code, "global::Doka.EntityFrameworkCore.Graph.Tests.AmbiguousKnownTypeProbe.ClrType")
                : code;
        });

    private static void AssertAmbiguousClrTypes(
        Type firstType,
        Type secondType,
        IModel baselineModel,
        IEntityType alpha,
        IEntityType beta
    )
    {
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
            property => Assert.Same(secondType, property.FieldInfo!.DeclaringType));
    }
}
