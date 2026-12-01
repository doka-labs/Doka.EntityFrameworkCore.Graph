namespace Doka.EntityFrameworkCore.Graph.Tests.Adjacency;

public sealed partial class GraphAdjacencyMaintenanceTests
{
    /// <summary>Verifies lifetime retires dependants before generations and scope.</summary>
    [Theory]
    [InlineData((int)GraphAdjacencyRetirementScope.OriginalDependencies, false, 4)]
    [InlineData((int)GraphAdjacencyRetirementScope.DerivedRows, false, 5)]
    [InlineData((int)GraphAdjacencyRetirementScope.Generation, false, 6)]
    [InlineData((int)GraphAdjacencyRetirementScope.Instance, false, 7)]
    [InlineData((int)GraphAdjacencyRetirementScope.Instance, true, 2)]
    public async Task RetireAsync_Lifetime_RetiresDependantsBeforeGenerationsAndScope(
        int scopeValue,
        bool setBased,
        int roleCount
    )
    {
        // Arrange
        var scope = (GraphAdjacencyRetirementScope)scopeValue;
        List<string> calls = [];

        // Act
        await GraphAdjacencyMaintenance.RetireAsync(
            new RetirementAdapter(calls, setBased),
            scope,
            CancellationToken.None);

        // Assert
        var roles = calls
            .Where(value => value is not ("fences" or "batch"))
            .ToArray();

        Assert.Equal(roleCount, roles.Length);
        Assert.Equal(
            scope switch
            {
                GraphAdjacencyRetirementScope.Instance => "fences",
                GraphAdjacencyRetirementScope.OriginalDependencies => "SimpleArc",
                _ => "batch",
            },
            calls[0]);

        Assert.Equal(
            scope switch
            {
                GraphAdjacencyRetirementScope.Instance => "Scope",
                GraphAdjacencyRetirementScope.Generation => "Generation",
                GraphAdjacencyRetirementScope.DerivedRows => "CompactNode",
                _ => "CompactOriginal",
            },
            roles[^1]);

        Assert.True(setBased || Array.IndexOf(roles, "MultiArc") < Array.IndexOf(roles, "MultiOwner"));
    }
}
