namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostProofModelIndexTests
{
    [Fact]
    public void WithDirectCapture_RequestedDirect_CaptureAddsActualSourceAdmissionWithoutChangingTheModelIndex()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => Configure(model, "none"));
        var actualModel = context.Model;
        var ordinary = GraphModelMapping.GetHostProofIndex(actualModel);
        var definition = GraphModelMapping.Get(actualModel, typeof(SelectedGraph));

        // Act
        var capture = ordinary.WithDirectCapture(definition);
        var plan = GraphHostProofSavePlan.Create(GraphContextRental.Capture(context, actualModel), capture, [], []);

        // Assert
        Assert.Same(GraphHostProofModelIndex.Empty, ordinary);
        Assert.Same(ordinary, GraphModelMapping.GetHostProofIndex(actualModel));
        Assert.Same(capture, plan.Index);
        Assert.Same(definition, Assert.Single(capture.Definitions));
        Assert.NotEmpty(capture.Find(actualModel.FindEntityType(typeof(ProofEdge))!)!.AdjacencyBindings);
        Assert.Null(ordinary.Find(actualModel.FindEntityType(typeof(ProofEdge))!));
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
