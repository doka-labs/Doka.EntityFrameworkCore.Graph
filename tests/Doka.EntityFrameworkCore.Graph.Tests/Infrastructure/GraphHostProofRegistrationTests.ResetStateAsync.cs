namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostProofRegistrationTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ResetStateAsync_PoolResetAndNormalScopeDisposal_DetachTheExactParticipationOnce(
        bool asynchronous
    )
    {
        // Arrange
        using var fixture = new HostProofTestFixture();
        var participation = new Participation();
        fixture.State.BindNativeParticipation(participation);
        fixture.State.BindNativeParticipation(participation);
        var reset = fixture
            .Context
            .GetService<IEnumerable<IResettableService>>()
            .OfType<GraphHostProofPoolReset>()
            .Single();

        // Act
        if (asynchronous)
        {
            await reset.ResetStateAsync(TestContext.Current.CancellationToken);
        }
        else
        {
            reset.ResetState();
        }

        // WHY: This test deliberately exercises synchronous context disposal and the resulting rental/lifetime
        // boundary.
        // ReSharper disable once MethodHasAsyncOverload
        fixture.Context.Dispose();

        // WHY: Run fixture/context cleanup before asserting participation was disposed exactly once and no native
        // connection was opened.
        // ReSharper disable once DisposeOnUsingVariable
        fixture.Dispose();

        // Assert
        Assert.Equal(1, participation.Disposals);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
