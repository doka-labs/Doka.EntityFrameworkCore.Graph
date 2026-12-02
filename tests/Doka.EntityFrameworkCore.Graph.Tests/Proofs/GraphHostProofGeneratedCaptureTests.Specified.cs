namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostProofGeneratedCaptureTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Specified_ExplicitNullOrZeroPreflightAvailability_IsDistinctFromAnUnknownOutput(
        bool zero
    )
    {
        // Arrange
        using var fixture = new HostProofTestFixture();
        var call = fixture.AddNode();
        var selected = StorageOutput(fixture, call.Node);
        object? value = zero
            ? 0L
            : null;

        // Act
        var known = new GraphHostProofOutputSlot(call.Node, selected, GraphValue.Specified(value));
        var unknown = new GraphHostProofOutputSlot(call.Node, selected);

        // Assert
        Assert.True(known.InitialValue.IsSpecified);
        Assert.Equal(value, known.InitialValue.Value);
        Assert.False(unknown.InitialValue.IsSpecified);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
