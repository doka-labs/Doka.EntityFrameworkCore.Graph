namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphMutationQualificationTests
{
    [Theory]
    [InlineData("name")]
    [InlineData("type")]
    public async Task EnsureAsync_ATypedDataClaim_RequiresItsExactDeclaredNameAndPayloadType(
        string mismatch
    )
    {
        // Arrange
        using var fixture = new MutationForwardingFixture(MutationForwardingFixture.ConfigureData);
        var edge = fixture
            .Context
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty)
            .Mutations()
            .Edge(1, 2);

        var note = new GraphData<string?>(
            mismatch is "name"
                ? "unknown"
                : "probe");

        // Act
        var error = await Record.ExceptionAsync(() => edge
            .WithData(note)
            .EnsureAsync(new EdgeInput<long>(1, 2), null, TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.UnsupportedCombination,
            Assert.IsType<GraphQueryException>(error)
                .Reason);

        Assert.Equal(0, fixture.Executor.Calls);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EnsureAsync_CanceledTerminals_PreserveTheOriginalSignalBeforeExecutorOrPayloadWork(
        bool data
    )
    {
        // Arrange
        using var fixture = new MutationForwardingFixture(MutationForwardingFixture.ConfigureData);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        await cancellation.CancelAsync();
        var edge = fixture
            .Context
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty)
            .Mutations()
            .Edge(1, 2);

        var values = new MutationProbeValues();

        // Act
        var error = await Record.ExceptionAsync(() => data
            ? edge
                .WithData(MutationForwardingFixture.Probe)
                .EnsureAsync(new EdgeInput<long>(1, 2), values, cancellation.Token)
            : edge.RemoveAsync(cancellation.Token));

        // Assert
        Assert.Equal(
            cancellation.Token,
            Assert.IsType<OperationCanceledException>(error, exactMatch: false)
                .CancellationToken);

        Assert.Equal(0, values.Reads);
        Assert.Equal(0, fixture.Executor.Calls);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
