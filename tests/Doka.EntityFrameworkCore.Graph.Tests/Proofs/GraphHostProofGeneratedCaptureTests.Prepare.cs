namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostProofGeneratedCaptureTests
{
    [Theory]
    [InlineData("missing")]
    [InlineData("duplicate")]
    [InlineData("foreign-selection")]
    public void Prepare_AClosedPlan_RejectsMissingDuplicateOrFabricatedRequiredOutputSelection(
        string kind
    )
    {
        // Arrange
        using var fixture = new HostProofTestFixture();
        var call = fixture.AddNode();
        var selected = StorageOutput(fixture, call.Node);
        var actual = new GraphHostProofOutputSlot(call.Node, selected);
        IReadOnlyList<GraphHostProofOutputSlot> outputs = kind switch
        {
            "missing" => [],
            "duplicate" => [actual, actual],
            _ =>
            [
                new GraphHostProofOutputSlot(
                    call.Node,
                    new GraphHostProofPropertySelection(selected.Metadata, selected.OutputRoles)),
            ],
        };

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => fixture.Prepare(
            [call.Node],
            outputs,
            limit: 16,
            owner: null,
            cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.InvalidRequest,
            Assert.IsType<GraphQueryException>(error)
                .Reason);

        Assert.Equal(0, fixture.Executor.Calls);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
