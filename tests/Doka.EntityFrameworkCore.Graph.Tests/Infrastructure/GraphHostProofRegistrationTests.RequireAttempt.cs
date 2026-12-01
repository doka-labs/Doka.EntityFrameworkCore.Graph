namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostProofRegistrationTests
{
    [Fact]
    public void RequireAttempt_Reset_RevokesReferencesBeforeCleanupAndPreservesPrimaryAndCleanupOrder()
    {
        // Arrange
        using var fixture = new HostProofTestFixture();
        var call = fixture.AddNode();
        var primary = new InvalidOperationException("Host save failed.");
        var childCleanup = new InvalidOperationException("Child cleanup failed.");
        var rentalCleanup = new InvalidOperationException("Rental cleanup failed.");
        var owner = new HostProofTestOwner { EndFailure = childCleanup };
        using var attempt = fixture.Prepare(
            [call.Node],
            owner: owner,
            outputs: null,
            limit: 16,
            cancellationToken: TestContext.Current.CancellationToken);

        attempt.BindWriteSet(call.Entries, call.Adapter);
        attempt.BeforeExecute(fixture.Context.GetService<IRelationalConnection>());
        attempt.RecordPrimary(primary);
        var participation = new Participation { Failure = rentalCleanup };
        fixture.State.BindNativeParticipation(participation);

        // Act
        var error = Record.Exception(fixture.State.ResetState);
        var repeated = Record.Exception(fixture.State.ResetState);

        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var missing = Record.Exception(() => fixture.State.RequireAttempt());

        // Assert
        Assert.Same(primary, error);
        Assert.Null(repeated);
        Assert.Equal(
            GraphQueryFailureReason.MissingExecutor,
            Assert.IsType<GraphQueryException>(missing)
                .Reason);

        Assert.Equal(new[] { childCleanup, rentalCleanup }, owner.Cleanup);
        Assert.Equal(1, participation.Disposals);
        Assert.Equal(1, owner.Ends);
        Assert.Equal(0, attempt.Execution.RetainedRecords);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
