namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphAdmittedSourceLayoutTests
{
    /// <summary>Deep image consumers keep actual source/role/parent identity and only finite address fields.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Select_ActualOpaqueOwnerChain_HasClosedAdmittedLayoutAndFiniteInstalledInventory(
        bool installed
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => Configure(model, installed, complete: false));
        var definition = OfflineModelFixture.Descriptor<ImageGraph>(context);
        var sources = definition
            .Sources
            .Where(source => GraphSourceScope.IsAuxiliary(source.Kind))
            .ToArray();

        // Act
        var layouts = sources
            .Select(source => GraphWorksetDescriptor.AdmittedLayout(
                definition,
                source,
                GraphSourceScope.OwnerRole(source)))
            .ToArray();

        var selected = sources
            .Select(source => GraphSourceScope.RequiresOwnerImage(definition, source))
            .ToArray();

        // Assert
        Assert.Equal(4, sources.Length);
        Assert.All(selected, Assert.True);
        Assert.Contains(sources, source => source.Kind is GraphSourceKind.DurationSection);
        Assert.Contains(sources, source => source.Kind is GraphSourceKind.Recurrence);
        Assert.Contains(layouts, layout => layout.Parent!.Kind is GraphSourceKind.Recurrence);
        Assert.Equal(
            installed
                ? 5
                : 0,
            definition.Workset.InstalledObservedEntities.Count());

        Assert.DoesNotContain(
            definition.Workset.InstalledObservedEntities,
            entity => entity.Name
                == definition.Workset.ObservedEntityName(
                    definition.Sources.Single(source => source.Kind is GraphSourceKind.Edge)
                        .Path));

        foreach (var layout in layouts)
        {
            Assert.Equal(GraphObservedRelationPurpose.Admitted, layout.Purpose);
            Assert.Same(GraphSourceScope.OwnerRole(layout.Source), layout.OwnerRole);
            Assert.Same(
                GraphSourceScope
                    .Resolve(definition, layout.Source)[1],
                layout.Parent);

            Assert.Empty(layout.PrincipalKey);
            Assert.Empty(layout.CanonicalKey);
            Assert.Equal(
                layout.Source.Metadata.FindPrimaryKey()!.Properties,
                layout.PrimaryKey.Select(index => layout.Fields[index].Origin));

            Assert.DoesNotContain(layout.Fields, field => field.Origin.Name is "FromUtc" or "UntilUtc" or "Duration");
            Assert.Throws<GraphMappingException>(() => layout.Endpoint);
            Assert.Throws<GraphMappingException>(() => layout.DependentSource);
            layout.RequireDefinition(definition);

            if (installed)
            {
                var mapped = definition.Workset.InstalledObserved(layout);
                Assert.Null(mapped.PrincipalIndex);
                Assert.Null(mapped.CanonicalIndex);
                Assert.False(mapped.SourceIndex.IsUnique);
                Assert.Single(mapped.Rows.GetIndexes());
                Assert.Equal(
                    layout.Fields.Select(field => field.Carrier.Name),
                    mapped.StoredFields.Select(field => field.GetColumnName()));
            }
        }

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Complete components do not acquire opaque whole-key image dependencies.</summary>
    [Fact]
    public void Select_CompleteComponentPaths_DoNotSelectUnusedAdmittedTables()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => Configure(model, true, complete: true));
        var definition = OfflineModelFixture.Descriptor<ImageGraph>(context);
        var sources = definition
            .Sources
            .Where(source => GraphSourceScope.IsAuxiliary(source.Kind))
            .ToArray();

        // Act
        var selected = sources
            .Select(source => GraphSourceScope.RequiresOwnerImage(definition, source))
            .ToArray();

        // Assert
        Assert.All(selected, Assert.False);
        Assert.Empty(definition.Workset.InstalledObservedEntities);
        Assert.Contains(
            sources.Select(GraphSourceScope.OwnerRole),
            role =>
                role.KeyBinding!.Components.Any(component => component.Path.Count > 0));

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Named edges and structural roots bypass image-chain traversal without losing source identity.</summary>
    [Fact]
    public void Select_MultigraphAndStructuralSources_HaveNoOpaqueSimpleOwnerImage()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => GraphFeatureOwnerIndexModel.Configure(model, scoped: false));
        var definition = OfflineModelFixture.Descriptor<FeatureGraph>(context);

        // Act
        var selected = definition
            .Sources
            .Select(source => GraphSourceScope.RequiresOwnerImage(definition, source))
            .ToArray();

        // Assert
        Assert.All(selected, Assert.False);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Bound schema selection and immutable purpose selection consume the same declaration shape.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Select_BoundAndRuntimeOwnerImageSelection_HaveIdenticalDeepSourcePaths(
        bool complete
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => Configure(model, false, complete));
        var definition = OfflineModelFixture.Descriptor<ImageGraph>(context);
        var builder = new ModelBuilder(
            context
                .GetService<IConventionSetBuilder>()
                .CreateConventionSet());

        Configure(builder, false, complete);
        var bound = Assert.Single(
            GraphModelCompiler.Bind(
                (IConventionModel)builder.Model,
                GraphDeclarationStore.Get(builder.Model)));

        // Act
        var before = bound
            .Sources
            .Where(source => GraphSourceScope.RequiresOwnerImage(bound, source))
            .Select(source => source.Path)
            .ToArray();

        var after = definition
            .Sources
            .Where(source => GraphSourceScope.RequiresOwnerImage(definition, source))
            .Select(source => source.Path)
            .ToArray();

        // Assert
        Assert.Equal(before, after);
        Assert.Equal(
            complete
                ? 0
                : 4,
            after.Length);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
