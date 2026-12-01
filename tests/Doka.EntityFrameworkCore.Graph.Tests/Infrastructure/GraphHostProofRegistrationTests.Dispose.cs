namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostProofRegistrationTests
{
    [Fact]
    public void Dispose_NormalNonpooledContextDisposal_DetachesParticipationWithoutAPoolResetAlias()
    {
        // Arrange
        using var fixture = new HostProofTestFixture();
        var participation = new Participation();
        fixture.State.BindNativeParticipation(participation);

        // Act
        fixture.Context.Dispose();
        var afterContext = participation.Disposals;

        // WHY: Run fixture/context cleanup before asserting participation was disposed exactly once and no native
        // connection was opened.
        // ReSharper disable once DisposeOnUsingVariable
        fixture.Dispose();

        // Assert
        Assert.Equal(1, afterContext);
        Assert.Equal(1, participation.Disposals);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
