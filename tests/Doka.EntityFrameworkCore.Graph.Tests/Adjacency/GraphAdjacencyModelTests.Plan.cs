namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphAdjacencyModelTests
{
    [Theory]
    [InlineData("empty")]
    [InlineData("blank")]
    [InlineData("missing")]
    public void Plan_MissingNative_CheckRenderingRejectsAfterARealPolicyPlanBaseline(
        string variant
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(MappingDefinitions.ConfigureBasic);
        var model = new ModelBuilder(
            context
                .GetService<IConventionSetBuilder>()
                .CreateConventionSet());

        MappingDefinitions.ConfigureBasic(model);
        model.HasGraph<BasicGraph>(graph => graph.Adjacency(storage => storage.ToTables("Checked")));
        var native = context
            .GetService<IEnumerable<IGraphProviderModelPolicy>>()
            .Single();

        var definition = GraphModelCompiler
            .Bind(
                (IConventionModel)model.Model,
                GraphDeclarationStore.Get(model.Model))
            .Single();

        GraphAdjacencyModelConvention.Apply((IConventionModel)model.Model, [definition], native);
        native.Qualify(definition);
        var baseline = GraphIndexPlanner.Plan(definition, native);
        var missing = new MissingChecksPolicy(native, variant);

        // Act
        var error = Record.Exception(() => GraphIndexPlanner.Plan(definition, missing));

        // Assert
        Assert.NotEmpty(baseline.AdjacencyChecks!);
        Assert.Equal(
            GraphMappingFailureReason.NativeFacetUnsupported,
            Assert.IsType<GraphMappingException>(error)
                .Reason);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
