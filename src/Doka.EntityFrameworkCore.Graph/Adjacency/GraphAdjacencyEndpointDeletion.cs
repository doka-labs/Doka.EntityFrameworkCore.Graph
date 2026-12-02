namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Selects the native delete action of one adjacency endpoint witness.</summary>
internal static class GraphAdjacencyEndpointDeletion
{
    private const string SqlServer = "Microsoft.EntityFrameworkCore.SqlServer";

    /// <summary>Returns the delete action for an endpoint witness on the arc table or on the compact node map.</summary>
    /// <param name="providerName">The EF provider that owns the native schema.</param>
    /// <param name="onCompactNodeMap">Whether the witness lives on the compact node map instead of the arc table.</param>

    // WHY: On the arc table both endpoint witnesses reference the same node table, which SQL Server rejects as
    // multiple cascade paths (Msg 1785). SQL Server applies all CASCADE actions of a DELETE before it checks any
    // NO ACTION, so a Host cascade from nodes through edges still removes the arcs there. MariaDB, MySQL and PostgreSQL
    // reject such a raw node delete under NO ACTION or RESTRICT (measured), so they keep CASCADE. The compact node map
    // has one witness per node table and keeps CASCADE everywhere.
    // https://learn.microsoft.com/sql/relational-databases/tables/primary-and-foreign-key-constraints
    internal static DeleteBehavior For(
        string providerName,
        bool onCompactNodeMap
    ) => !onCompactNodeMap && providerName == SqlServer
        ? DeleteBehavior.NoAction
        : DeleteBehavior.Cascade;
}
