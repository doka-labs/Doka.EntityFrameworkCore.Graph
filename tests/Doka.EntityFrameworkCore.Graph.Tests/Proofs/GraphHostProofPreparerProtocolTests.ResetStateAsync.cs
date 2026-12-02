namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostProofPreparerProtocolTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ResetStateAsync_Per_SaveNativeResetPreservesThePreparedRentalUntilPoolReset(
        bool asynchronous
    )
    {
        // Arrange
        using var fixture = new HostProofTestFixture();
        var call = fixture.AddNode();
        using var attempt = fixture.Prepare(
            [call.Node],
            outputs: null,
            limit: 16,
            owner: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var wrapper = fixture.Context.GetService<ICommandBatchPreparer>();

        // Act
        if (asynchronous)
        {
            await wrapper.ResetStateAsync(TestContext.Current.CancellationToken);
        }
        else
        {
            // WHY: This theory explicitly verifies the synchronous reset branch separately from ResetStateAsync.
            // ReSharper disable once MethodHasAsyncOverload
            wrapper.ResetState();
        }

        var current = fixture.State.RequireAttempt();
        fixture.State.ResetState();

        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => fixture.State.RequireAttempt());

        // Assert
        Assert.Same(attempt, current);
        Assert.Equal(1, fixture.Preparer.Resets);
        Assert.Equal(
            GraphQueryFailureReason.MissingExecutor,
            Assert.IsType<GraphQueryException>(error)
                .Reason);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
