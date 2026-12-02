namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostProofRegistrationTests
{
    [Fact]
    public void BindNativeParticipation_ALiveDifferentParticipation_CannotReplaceOrDetachTheActualRentalHandle()
    {
        // Arrange
        using var fixture = new HostProofTestFixture();
        var actual = new Participation();
        var other = new Participation();
        fixture.State.BindNativeParticipation(actual);

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var replacement = Record.Exception(() => fixture.State.BindNativeParticipation(other));

        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var foreignRelease = Record.Exception(() => fixture.State.ReleaseNativeParticipation(other));
        fixture.State.ReleaseNativeParticipation(actual);
        fixture.State.ResetState();

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.InvalidRequest,
            Assert.IsType<GraphQueryException>(replacement)
                .Reason);

        Assert.Equal(
            GraphQueryFailureReason.InvalidRequest,
            Assert.IsType<GraphQueryException>(foreignRelease)
                .Reason);

        Assert.Equal(1, actual.Disposals);
        Assert.Equal(0, other.Disposals);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
