namespace Doka.EntityFrameworkCore.Graph;

// WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
// exchange them as object.
/// <summary>Preserves selected scalar values and exact original or parent-page correspondence.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed record GraphRelationalFeatureRow<TNodeKey>(
    int Ordinal,
    int OwnerOrdinal,
    object?[] Values,
    object? Key,
    IGraphFeatureEdgeFacts<TNodeKey>? EdgeFacts,
    object?[] Locator
)
    where TNodeKey : notnull;
