namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
// exchange them as object.
/// <summary>Preserves a parameter's actual native mapping and its unconverted model value.</summary>
internal sealed record MySqlGraphParameter(
    string Name,
    RelationalTypeMapping Mapping,
    object? Value,
    bool? IsNullable = null
);
