namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphCompiledModelTests
{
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
}
