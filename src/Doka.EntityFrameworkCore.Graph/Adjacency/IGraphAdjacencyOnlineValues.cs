namespace Doka.EntityFrameworkCore.Graph;

// WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
// exchange them as object.
/// <summary>Reads already decoded native scalars without allocating a callback for tuple interpretation.</summary>
internal interface IGraphAdjacencyOnlineValues
{
    /// <summary>Gets one mapped native scalar in the shared durable tuple.</summary>
    object? Read(
        GraphAdjacencyOnlineCoordinate coordinate
    );
}
