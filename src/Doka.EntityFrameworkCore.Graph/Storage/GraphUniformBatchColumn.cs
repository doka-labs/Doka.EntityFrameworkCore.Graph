namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Identifies one immutable uniform column without evaluating converters or custom equality.</summary>
internal static class GraphUniformBatchColumn
{
    // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them as
    // object.
    /// <summary>Checks an entire validated finite input column for one reusable native parameter value.</summary>
    internal static bool TryGet(
        RelationalTypeMapping mapping,
        IReadOnlyList<object?[]> rows,
        int column,
        out object? value
    ) => TryGet(mapping, rows, 0, rows.Count, column, out value);

    // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them as
    // object.
    /// <summary>Checks only the current native command chunk; other chunks cannot supply its parameter value.</summary>
    internal static bool TryGet(
        RelationalTypeMapping mapping,
        IReadOnlyList<object?[]> rows,
        int offset,
        int count,
        int column,
        out object? value
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        ArgumentOutOfRangeException.ThrowIfNegative(column);
        value = null;

        if (count == 0
            || offset > rows.Count
            || count > rows.Count - offset
            || !EligibleMapping(mapping))
        {
            return false;
        }

        var first = rows[offset][column];

        if (!ImmutableValue(first))
        {
            return false;
        }

        for (var index = 1; index < count; index++)
        {
            var current = rows[offset + index][column];

            if (!SameImmutableValue(first, current))
            {
                return false;
            }
        }

        value = first;

        return true;
    }

    // WHY: A mapped column value carries the CLR type of its EF Core property; EF Core and ADO.NET exchange it as
    // object.
    /// <summary>Checks an internally supplied uniform default without creating synthetic row arrays.</summary>
    internal static bool CanReuseValue(
        RelationalTypeMapping mapping,
        object? value
    ) => EligibleMapping(mapping) && ImmutableValue(value);

    private static bool EligibleMapping(
        RelationalTypeMapping mapping
    )
    {
        if (mapping.Converter is not { } converter)
        {
            return true;
        }

        var type = converter.GetType();

        // WHY: Arbitrary converters can observe each binding or convert nulls. The exact EF
        // enum codec is fixed pure numeric conversion; subclasses and composed codecs stay per-cell.
        return type.IsGenericType && type.GetGenericTypeDefinition() == typeof(EnumToNumberConverter<,>);
    }

    // WHY: A mapped column value carries the CLR type of its EF Core property; EF Core and ADO.NET exchange it as
    // object.
    private static bool ImmutableValue(
        object? value
    ) => value is null
            or bool
            or byte
            or sbyte
            or short
            or ushort
            or int
            or uint
            or long
            or ulong
            or char
            or string
            or Guid
        || value.GetType()
            .IsEnum;

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private static bool SameImmutableValue(
        object? first,
        object? current
    )
    {
        if (first is null)
        {
            return current is null;
        }

        if (current is null
            || first.GetType() != current.GetType())
        {
            return false;
        }

        // WHY: Only the closed built-in value set reaches Equals. A custom Equals override,
        // native SQL collation or reference-wrapper identity never decides parameter reuse.
        return first is string text
            ? StringComparer.Ordinal.Equals(text, (string)current)
            : first.Equals(current);
    }
}
