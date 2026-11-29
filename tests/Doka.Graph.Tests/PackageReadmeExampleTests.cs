namespace Doka.Graph.Tests;

/// <summary>Runs the example of the Doka.Graph package README.</summary>
public sealed class PackageReadmeExampleTests
{
    /// <summary>A rolled-back graph scope leaves the Host transaction usable.</summary>
    [Fact]
    public void CanContinue_ScopeRolledBack_ReturnsTrue()
    {
        // Arrange
        var exception = new GraphException(GraphErrorCode.MutationRejected, "Rejected.");
        GraphFailures.AttachCompletedBoundary(exception, GraphRollbackDisposition.ScopeRolledBackHostUsable, []);

        // Act
        var canContinue = PackageReadmeExamples.CanContinue(exception);

        // Assert
        Assert.True(canContinue);
    }

    /// <summary>A required Host rollback forbids further work in the transaction.</summary>
    [Fact]
    public void CanContinue_HostRollbackRequired_ReturnsFalse()
    {
        // Arrange
        var exception = new GraphException(GraphErrorCode.MutationRejected, "Rejected.");
        GraphFailures.AttachCompletedBoundary(exception, GraphRollbackDisposition.HostRollbackRequired, []);

        // Act
        var canContinue = PackageReadmeExamples.CanContinue(exception);

        // Assert
        Assert.False(canContinue);
    }

    /// <summary>An exception without failure information promises no safe continuation.</summary>
    [Fact]
    public void CanContinue_NoFailureInformation_ReturnsFalse()
    {
        // Arrange
        var exception = new InvalidOperationException("Native failure.");

        // Act
        var canContinue = PackageReadmeExamples.CanContinue(exception);

        // Assert
        Assert.False(canContinue);
    }
}
