namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
// exchange them as object.
/// <summary>Retains only a bounded original locator before any traversal admission is examined.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed record MySqlGraphCandidate(
    object?[] Locator
);
