namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Selects the native delete action of adjacency endpoint witnesses per provider and layout.</summary>
public sealed class GraphAdjacencyEndpointDeletionTests
{
    /// <summary>Only SQL Server arc witnesses avoid a second cascade path; every map witness cascades.</summary>
    [Theory]
    [InlineData("Microsoft.EntityFrameworkCore.SqlServer", false, DeleteBehavior.NoAction)]
    [InlineData("Microsoft.EntityFrameworkCore.SqlServer", true, DeleteBehavior.Cascade)]
    [InlineData("Npgsql.EntityFrameworkCore.PostgreSQL", false, DeleteBehavior.Cascade)]
    [InlineData("Microsoft.EntityFrameworkCore.Sqlite", false, DeleteBehavior.Cascade)]
    [InlineData("Doka.EntityFrameworkCore.MySql", false, DeleteBehavior.Cascade)]
    public void For_ProviderAndWitnessTable_SelectsTheNativeDeleteAction(
        string providerName,
        bool onCompactNodeMap,
        DeleteBehavior expected
    )
    {
        // Arrange
        var provider = providerName;

        // Act
        var action = GraphAdjacencyEndpointDeletion.For(provider, onCompactNodeMap);

        // Assert
        Assert.Equal(expected, action);
    }
}
