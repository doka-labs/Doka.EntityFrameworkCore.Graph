namespace Doka.EntityFrameworkCore.Graph;

// WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
// exchange them as object.
/// <summary>Retains a declared constant with its actual value type.</summary>
internal sealed record GraphConstantValue(
    Type ValueType,
    object? Value
);
