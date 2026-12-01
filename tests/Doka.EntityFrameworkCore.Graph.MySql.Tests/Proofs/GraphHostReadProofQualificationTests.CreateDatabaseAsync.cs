namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostReadProofQualificationTests
{
    /// <summary>Rejects a dependency that would compare its domain with different native text semantics.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CreateDatabaseAsync_IncompatibleDependencyDomainCollation_IsNotQualified(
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
                model => Configure(model, incompatibleCollation: true),
                hostFilters: false,
                accessRuleFilter: false,
                cancellationToken: cancellationToken);
        });

        // Assert
        var mapping = Assert.IsType<GraphMappingException>(failure);
        Assert.Equal(GraphMappingFailureReason.NativeFacetUnsupported, mapping.Reason);
    }
}
