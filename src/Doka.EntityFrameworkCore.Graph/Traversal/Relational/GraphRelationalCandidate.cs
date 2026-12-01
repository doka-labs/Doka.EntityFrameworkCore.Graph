namespace Doka.EntityFrameworkCore.Graph;

// WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
// exchange them as object.
/// <summary>Retains only a complete physical locator for one charged native candidate.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed record GraphRelationalCandidate(object?[] Locator);
