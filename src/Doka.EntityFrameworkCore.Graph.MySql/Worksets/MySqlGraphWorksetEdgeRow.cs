namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
// exchange them as object.
/// <summary>Combines only scalar anchor components and the existing native admission projection.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed record MySqlGraphWorksetEdgeRow<TNodeKey>(
    object?[] Anchor,
    MySqlGraphEdgeRow<TNodeKey> Edge
)
    where TNodeKey : notnull;
