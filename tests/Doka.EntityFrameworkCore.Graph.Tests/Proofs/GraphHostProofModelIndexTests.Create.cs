namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostProofModelIndexTests
{
    [Fact]
    public void Create_RequestedDirect_CaptureRejectsForeignModelDespiteTheSharedEmptyIndex()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var first = fixture.Create(model => Configure(model, "none", payloadLength: 16));
        using var second = fixture.Create(model => Configure(model, "none", payloadLength: 128));
        var firstIndex = GraphModelMapping.GetHostProofIndex(first.Model);
        var secondIndex = GraphModelMapping.GetHostProofIndex(second.Model);
        var capture = firstIndex.WithDirectCapture(GraphModelMapping.Get(first.Model, typeof(SelectedGraph)));

        // Act
        var failure = Record.Exception(() => GraphHostProofSavePlan.Create(

            // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
            // ReSharper disable once AccessToDisposedClosure
            GraphContextRental.Capture(
                second,

                // WHY: Record.Exception reads the model synchronously, before the captured context is disposed.
                // ReSharper disable once AccessToDisposedClosure
                second.Model),
            capture,
            [],
            []));

        // Assert
        Assert.NotSame(first.Model, second.Model);
        Assert.Same(firstIndex, secondIndex);
        Assert.Equal(
            GraphQueryFailureReason.InvalidRequest,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
