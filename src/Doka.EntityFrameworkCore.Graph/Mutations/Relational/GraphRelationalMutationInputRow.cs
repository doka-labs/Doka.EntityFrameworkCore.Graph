namespace Doka.EntityFrameworkCore.Graph;

// WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
// exchange them as object.
/// <summary>Retains one bounded native input row and its exact insertion ordinal.</summary>
internal sealed record GraphRelationalMutationInputRow(
    long Ordinal,
    object?[] Values
);
