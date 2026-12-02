namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphNodeIndexMappingTests
{
    /// <summary>A synchronous owner cannot be erased or rebound through manifest-controlled entity names.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Read_SynchronousRevisionOwner_CannotBeDroppedOrSubstituted(
        bool substitute
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();

        // WHY: A captured configuration gives each adversarial case its own cached model before annotation mutation.
        // ReSharper disable once ConvertToConstant.Local
        var storage = GraphNodeIndexStorage.Process;
        using var context = fixture.Create(model => Configure(model, storage, GraphNodeIndexVisibility.Synchronous));
        var runtime = (RuntimeModel)context.Model;
        var document = JsonNode.Parse((string)runtime.FindAnnotation(GraphManifest.AnnotationName)!.Value!)!;
        var index = document[1]![0]![18]![0]!;

        if (substitute)
        {
            index[10]![0] = "Doka:Graph:NodeIndex:foreign:Header";
        }
        else
        {
            index[10] = null;
        }

        runtime.SetAnnotation(GraphManifest.AnnotationName, document.ToJsonString());

        // Act
        var failure = Record.Exception(() => GraphCompiledModelBindings.Read(runtime, typeof(BasicGraph)));

        // Assert
        var error = Assert.IsType<GraphMappingException>(failure);
        Assert.Equal(GraphMappingFailureReason.InvalidManifest, error.Reason);
        Assert.Contains("freshness owner", error.Message, StringComparison.Ordinal);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
