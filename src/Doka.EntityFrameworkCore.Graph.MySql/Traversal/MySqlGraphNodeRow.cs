namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
// exchange them as object.
/// <summary>Projects an existing node's stored canonical representative and admission fact.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed record MySqlGraphNodeRow<TNodeKey>(
    TNodeKey Key,
    bool Admitted,
    object?[] Locator
)
    where TNodeKey : notnull;
