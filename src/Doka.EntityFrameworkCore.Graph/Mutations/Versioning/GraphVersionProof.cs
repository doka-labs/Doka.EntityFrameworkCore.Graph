namespace Doka.EntityFrameworkCore.Graph;

// WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
// exchange them as object.
internal sealed record GraphVersionProof(
    string Entity,
    string Property,
    IReadOnlyList<GraphVersionField> Address,
    object? Value
);
