namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphLocalEdgeMutationTests
{
    /// <summary>Rejects a writable typed data declaration for a computed destination at model validation.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CreateDatabaseAsync_ComputedDestination_CannotBeDeclaredAsWritableTypedData(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            await using var database = await _fixture.CreateDatabaseAsync(
                target,
                ConfigureComputedDataAssignment,
                hostFilters: false,
                accessRuleFilter: false,
                cancellationToken: cancellationToken);
        });

        // Assert
        Assert.Equal(
            GraphMappingFailureReason.ProtectedWrite,
            Assert.IsType<GraphMappingException>(failure)
                .Reason);
    }
}
