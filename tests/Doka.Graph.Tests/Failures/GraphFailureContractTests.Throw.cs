namespace Doka.Graph.Tests;

public sealed partial class GraphFailureContractTests
{
    [Fact]
    public void Throw_RethrowingAnOldException_DoesNotRefreshItsAttachedFacts()
    {
        // Arrange
        var primary = new InvalidOperationException("Earlier operation.");
        GraphFailures.AttachCompletedBoundary(
            primary,
            GraphRollbackDisposition.ScopeRolledBackHostUsable,
            Array.Empty<Exception>());

        var previous = GraphFailures.Inspect(primary);

        // Act
        var rethrown = Record.Exception(() => GraphReadCleanup.Throw(primary));
        var info = GraphFailures.Inspect(rethrown!);

        // Assert
        Assert.Same(primary, rethrown);
        Assert.Same(previous, info);
    }
}
