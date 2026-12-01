namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostProofRegistrationTests
{
    [Fact]
    public void SaveChanges_Selected_SaveWithoutARealNativeOwnerFailsBeforeSql()
    {
        // Arrange
        using var fixture = new HostProofTestFixture();
        fixture.Context.Add(
            new BasicNode
            {
                GraphId = Guid.Empty,
                Id = 11,
            });

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => fixture.Context.SaveChanges());

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.MissingExecutor,
            Assert.IsType<GraphQueryException>(error)
                .Reason);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
        Assert.Equal(0, fixture.Executor.Calls);
    }

    [Fact]
    public void SaveChanges_ARegistrationModule_CannotClaimADifferentActualNativeProvider()
    {
        // Arrange
        using var fixture = new HostProofTestFixture(registrationType: typeof(TestRegistration));
        fixture.Context.Add(
            new BasicNode
            {
                GraphId = Guid.Empty,
                Id = 11,
            });

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => fixture.Context.SaveChanges());

        // Assert
        Assert.IsType<InvalidOperationException>(error);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
        Assert.Equal(0, fixture.Executor.Calls);
    }
}
