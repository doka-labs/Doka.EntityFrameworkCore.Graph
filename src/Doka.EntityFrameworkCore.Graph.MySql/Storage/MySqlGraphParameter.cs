namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
// exchange them as object.
/// <summary>Preserves a parameter's actual native mapping and its unconverted model value.</summary>
internal sealed record MySqlGraphParameter(
    string Name,
    RelationalTypeMapping Mapping,
    object? Value,
    bool? IsNullable = null
)
{
    /// <summary>Preserves the exact stored single when the server compares a locator as a double.</summary>
    internal static MySqlGraphParameter ForComparison(
        string name,
        RelationalTypeMapping mapping,
        object? value,
        bool nullable,
        bool native = false
    )
    {
        // WHY: The driver's shortest FLOAT literal roundtrips as a single, but a MySQL comparison
        // promotes both operands to double. Rebinding that shorter literal can miss the original row.
        if (value is float single
            && (native || mapping.Converter is null))
        {
            return new MySqlGraphParameter(name, DoubleTypeMapping.Default, (double)single, nullable);
        }

        return new MySqlGraphParameter(name, mapping, value, nullable);
    }
}
