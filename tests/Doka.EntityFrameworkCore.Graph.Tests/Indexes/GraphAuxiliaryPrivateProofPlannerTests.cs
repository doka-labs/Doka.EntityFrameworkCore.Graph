namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Separates complete auxiliary physical owners from their canonical graph-domain coordinates.</summary>
public sealed class GraphAuxiliaryPrivateProofPlannerTests
{
    // WHY: These finite name/key inputs are only read or copied; reuse their arrays across cases.
    private static readonly int[] s_indices0And1 = [0, 1];
    private static readonly string[] s_namesTenantGraph = ["Tenant", "Graph"];

    /// <summary>Preserves every actual PK member without requiring graph columns on an auxiliary child.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Plan_AuxiliaryPrivateOwners_UseCompletePhysicalPkAndActualDeclaredGraphOrigin(
        bool scoped
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(MappingDefinitions.ConfigureBasic);
        var model = new ModelBuilder(
            context
                .GetService<IConventionSetBuilder>()
                .CreateConventionSet());

        GraphFeatureOwnerIndexModel.Configure(model, scoped);
        CompositeKeys(model, scoped);
        DeclareAuxiliaryPrivateProofs(model);

        var definition = Assert.Single(
            GraphModelCompiler.Bind((IConventionModel)model.Model, GraphDeclarationStore.Get(model.Model)));

        var policy = context
            .GetService<IEnumerable<IGraphProviderModelPolicy>>()
            .Single();

        // Act
        var plan = GraphIndexPlanner.Plan(definition, policy);

        // Assert
        Assert.Equal(4, plan.PrivateProofs.Count);
        Assert.All(
            plan.PrivateProofs,
            requirement =>
            {
                var source = Assert.IsType<GraphBoundSource>(requirement.Source);
                var primary = source.EntityType.FindPrimaryKey()!;
                var components = Assert.IsType<IReadOnlyList<GraphBoundKeyComponent>>(
                    requirement.OwnerComponents,
                    exactMatch: false);

                Assert.True(GraphSourceScope.IsAuxiliary(source.Kind));
                Assert.Equal(2, primary.Properties.Count);
                Assert.Equal(primary.Properties, requirement.OwnerProperties);
                Assert.Equal(primary.Properties, components.Select(component => component.Property));
                Assert.Equal(s_indices0And1, components.Select(component => component.Index));
                Assert.All(
                    components,
                    component =>
                    {
                        Assert.Empty(component.Path);
                        Assert.Null(component.Literal);
                    });

                Assert.Equal(s_namesTenantGraph, requirement.GraphProperties.Select(property => property.Name));
                Assert.Equal(
                    requirement.GraphProperties,
                    requirement.GraphComponents!.Select(component => component.Property));

                if (scoped)
                {
                    Assert.Equal(source.GraphKey!.Properties, requirement.GraphProperties);
                    Assert.Contains(primary.Properties[0], requirement.GraphProperties);
                }
                else
                {
                    Assert.Null(source.GraphKey);
                    Assert.All(
                        requirement.GraphProperties,
                        property => Assert.NotSame(source.EntityType, property.DeclaringType));

                    Assert.Null(source.EntityType.FindProperty("Graph"));
                    Assert.Null(source.EntityType.FindProperty("Tenant"));
                }
            });

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    private static void DeclareAuxiliaryPrivateProofs(
        ModelBuilder model
    )
    {
        model.HasGraph<FeatureGraph>(graph =>
        {
            graph.Nodes<FeatureNode>(node => node.Validity(validity => validity
                .MultipleIntervals()
                .Intervals<FeatureWindow>(window => window.PrivateProofs(proof => proof
                    .Version()
                    .Incarnation()
                    .ToTable("FeatureWindowProofs")))));

            graph.Edges<FeatureEdge>(edge => edge
                .Durations(
                    FeatureGraph.Travel,
                    duration => duration.Segments<FeatureDuration>(section => section.PrivateProofs(proof => proof
                        .Version()
                        .Incarnation()
                        .ToTable("FeatureDurationProofs"))))
                .Validity(validity => validity
                    .MultipleIntervals()
                    .Recurring<FeatureRule>(rule => rule
                        .PrivateProofs(proof => proof
                            .Version()
                            .Incarnation()
                            .ToTable("FeatureRuleProofs"))
                        .Exceptions<FeatureExclusion>(exception => exception.PrivateProofs(proof => proof
                            .Version()
                            .Incarnation()
                            .ToTable("FeatureExceptionProofs"))))));
        });
    }

    private static void CompositeKeys(
        ModelBuilder model,
        bool scoped
    )
    {
        if (scoped)
        {
            model
                .Entity<FeatureWindow>()
                .HasKey(row => new
                {
                    row.Tenant,
                    row.StorageId,
                });

            model
                .Entity<FeatureRule>()
                .HasKey(row => new
                {
                    row.Tenant,
                    row.StorageId,
                });

            model
                .Entity<FeatureExclusion>()
                .HasKey(row => new
                {
                    row.Tenant,
                    row.StorageId,
                });

            model
                .Entity<FeatureDuration>()
                .HasKey(row => new
                {
                    row.Tenant,
                    row.StorageId,
                });
        }
        else
        {
            model
                .Entity<FeatureWindow>()
                .HasKey(row => new
                {
                    row.StorageId,
                    row.Owner,
                });

            model
                .Entity<FeatureRule>()
                .HasKey(row => new
                {
                    row.StorageId,
                    row.Owner,
                });

            model
                .Entity<FeatureExclusion>()
                .HasKey(row => new
                {
                    row.StorageId,
                    row.Rule,
                });

            model
                .Entity<FeatureDuration>()
                .HasKey(row => new
                {
                    row.StorageId,
                    row.Owner,
                });
        }
    }
}
