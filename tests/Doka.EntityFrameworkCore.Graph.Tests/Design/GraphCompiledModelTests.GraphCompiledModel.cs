namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphCompiledModelTests
{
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
}
