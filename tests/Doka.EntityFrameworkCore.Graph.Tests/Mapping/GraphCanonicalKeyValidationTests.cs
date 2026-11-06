using System.Text.Json.Nodes;

namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Preserves canonical tuple rules through convention and reconstructed-model frontends.</summary>
public sealed class GraphCanonicalKeyValidationTests
{
    /// <summary>Convention validation uses the dependent native tuple and requires canonical components.</summary>
    [Theory]
    [InlineData("canonical-type")]
    [InlineData("empty-native")]
    [InlineData("empty-components")]
    [InlineData("nullable-native")]
    public void BoundRolesRejectIncompleteCanonicalTuples(
        string variant
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(Configure);
        var builder = new ModelBuilder(
            context
                .GetService<IConventionSetBuilder>()
                .CreateConventionSet());

        Configure(builder);
        var original = Assert.Single(
            GraphModelCompiler.Bind(
                (IConventionModel)builder.Model,
                GraphDeclarationStore.Get(builder.Model)));

        var source = original.Sources.Single(value => value.Kind is GraphSourceKind.Edge);
        var key = source.SourceKey!;
        var native = variant switch
        {
            "empty-native" => Array.Empty<IConventionProperty>(),
            "nullable-native" => [source.EntityType.FindProperty("OptionalCode")!],
            _ => key.DependentForeignKey!,
        };

        source.SourceKey = new GraphBoundKey(
            variant is "canonical-type"
                ? typeof(Guid)
                : key.CanonicalType,
            key.Properties,
            key.CanonicalPaths,
            key.Selection,
            key.Navigation,
            key.PrincipalEntityType,
            key.Read,
            key.Split,
            key.Compose,
            key.BindingKind,
            native,
            key.PrincipalKey,
            key.CanonicalPrincipalKey,
            key.PrincipalSource,
            variant is "empty-components"
                ? []
                : key.Components);

        // Act
        var failure = Record.Exception(() => GraphModelValidator.Validate(original));

        // Assert
        Assert.Equal(GraphEndpointBindingKind.PrincipalJoin, key.BindingKind);
        Assert.Equal(
            GraphMappingFailureReason.CanonicalKeyTypeMismatch,
            Assert.IsType<GraphMappingException>(failure)
                .Reason);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Generated-profile reconstruction applies the same shape and native-nullability rules.</summary>
    [Theory]
    [InlineData("canonical-type")]
    [InlineData("empty-native")]
    [InlineData("empty-components")]
    [InlineData("nullable-native")]
    public void ReconstructedRolesRejectIncompleteCanonicalTuples(
        string variant
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            Configure(model);

            // WHY: This case mutates the runtime manifest. Its captured configuration and physical
            // table keep EF's ordinary model cache from sharing that mutable model with other cases.
            model
                .Entity<GraphObservedRelationLayoutTests.LookupEdge>()
                .ToTable("CanonicalTuple_" + variant);
        });

        var runtime = (RuntimeModel)context.Model;
        var baseline = GraphCompiledModelBindings.Read(
            runtime,
            typeof(GraphObservedRelationLayoutTests.LookupGraph));

        var manifest = JsonNode.Parse(
            (string)runtime.FindAnnotation(GraphManifest.AnnotationName)!.Value!)!;

        var definition = manifest[1]![0]!;
        var source = definition[12]!
            .AsArray()
            .Single(value =>
                value![1]!.GetValue<string>() == typeof(GraphObservedRelationLayoutTests.LookupEdge).FullName)!;

        var key = source[7]!;
        var fields = key[1]!;

        switch (variant)
        {
            case "canonical-type":
                definition[6] = GraphCompiledModelBindings.TypeToken(typeof(Guid));
                break;
            case "empty-native":
                fields[8]!
                    .AsArray()
                    .Clear();

                break;
            case "empty-components":
                key[2]!
                    .AsArray()
                    .Clear();

                fields[12]!
                    .AsArray()
                    .Clear();

                fields[10]!
                    .AsArray()
                    .Clear();

                break;
            case "nullable-native":
                fields[8]!
                    .AsArray()
                    .Clear();

                fields[8]!
                    .AsArray()
                    .Add(
                        new JsonArray(
                            source[1]!.GetValue<string>(),
                            "OptionalCode"));

                break;
        }

        runtime.SetAnnotation(GraphManifest.AnnotationName, manifest.ToJsonString());

        // Act
        var failure = Record.Exception(() => GraphCompiledModelBindings.Read(
            runtime,
            typeof(GraphObservedRelationLayoutTests.LookupGraph)));

        // Assert
        Assert.Contains(
            baseline.Sources,
            value => value.SourceKey?.BindingKind
                is GraphEndpointBindingKind.PrincipalJoin);

        Assert.Equal(
            GraphMappingFailureReason.CanonicalKeyTypeMismatch,
            Assert.IsType<GraphMappingException>(failure)
                .Reason);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>A genuine principal join retains distinct dependent and canonical component tuples.</summary>
    [Fact]
    public void ValidPrincipalJoinSurvivesBothModelFrontends()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(Configure);
        var builder = new ModelBuilder(
            context
                .GetService<IConventionSetBuilder>()
                .CreateConventionSet());

        Configure(builder);
        var bound = Assert.Single(
            GraphModelCompiler.Bind(
                (IConventionModel)builder.Model,
                GraphDeclarationStore.Get(builder.Model)));

        // Act
        var reconstructed = GraphCompiledModelBindings.Read(
            context.Model,
            typeof(GraphObservedRelationLayoutTests.LookupGraph));

        var before = bound.Sources.Single(value => value.Kind is GraphSourceKind.Edge)
            .SourceKey!;

        var after = reconstructed.Sources.Single(value => value.Kind is GraphSourceKind.Edge)
            .SourceKey!;

        // Assert
        Assert.Equal(GraphEndpointBindingKind.PrincipalJoin, before.BindingKind);
        Assert.Equal(before.BindingKind, after.BindingKind);
        Assert.Equal(
            before.DependentForeignKey!.Select(property => property.Name),
            after.DependentForeignKey.Select(property => property.Name));

        Assert.Equal(before.Components.Count, after.Components.Count);
        Assert.NotEqual(
            after.DependentForeignKey.Select(property => property.Name),
            after.CanonicalPrincipalKey.Select(property => property.Name));

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    private static void Configure(
        ModelBuilder model
    )
    {
        GraphObservedRelationLayoutTests.ConfigureLookup(model);
        model
            .Entity<GraphObservedRelationLayoutTests.LookupEdge>()
            .Property<string>("OptionalCode")
            .HasMaxLength(32)
            .IsRequired(false);
    }
}
