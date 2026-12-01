namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphNativeColumnFacts
{
    private static bool SameCopiedDomain(
        Column first,
        Column second
    ) => SameRepresentation(first, second)
        && StringComparer.OrdinalIgnoreCase.Equals(first.DataType, second.DataType)
        && first.Length == second.Length
        && first.Precision == second.Precision
        && first.Scale == second.Scale
        && first.TimePrecision == second.TimePrecision;

    private static bool SameForeignKeyDomain(
        Column first,
        Column second
    ) => SameCopiedDomain(first, second)
        || (StringComparer.OrdinalIgnoreCase.Equals(first.DataType, second.DataType)
            && first.DataType.ToLowerInvariant() is "char" or "varchar" or "binary" or "varbinary"
            && StringComparer.OrdinalIgnoreCase.Equals(first.CharacterSet, second.CharacterSet)
            && StringComparer.OrdinalIgnoreCase.Equals(first.Collation, second.Collation)
            && first.Precision == second.Precision
            && first.Scale == second.Scale
            && first.TimePrecision == second.TimePrecision
            && first.ColumnType.Contains("unsigned", StringComparison.OrdinalIgnoreCase)
            == second.ColumnType.Contains("unsigned", StringComparison.OrdinalIgnoreCase));

    private static bool SameEndpointComparisonDomain(
        Column first,
        Column second
    )
    {
        if (SameCopiedDomain(first, second))
        {
            return true;
        }

        if (!StringComparer.OrdinalIgnoreCase.Equals(first.DataType, second.DataType)
            || !StringComparer.OrdinalIgnoreCase.Equals(first.CharacterSet, second.CharacterSet)
            || !StringComparer.OrdinalIgnoreCase.Equals(first.Collation, second.Collation)
            || first.TimePrecision != second.TimePrecision
            || first.ColumnType.Contains("unsigned", StringComparison.OrdinalIgnoreCase)
            != second.ColumnType.Contains("unsigned", StringComparison.OrdinalIgnoreCase)
            || first.ColumnType.Contains("zerofill", StringComparison.OrdinalIgnoreCase)
            != second.ColumnType.Contains("zerofill", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return first.DataType.ToLowerInvariant() switch
        {
            "char" or "varchar" or "binary" or "varbinary" =>
                first.Precision == second.Precision && first.Scale == second.Scale,
            "decimal" or "numeric" => first.Length == second.Length && first.Precision == second.Precision,
            _ => false,
        };
    }

    private static bool IsFinite(
        Column column
    ) => column.DataType.Equals("enum", StringComparison.OrdinalIgnoreCase)
        || column.DataType.Equals("set", StringComparison.OrdinalIgnoreCase);

    internal static bool MatchesMappedColumn(
        Column column,
        IProperty property,
        bool nullable
    )
    {
        var mapping = property.GetRelationalTypeMapping();
        var type = MySqlGraphIdentityFacts.ScalarTypeNameBase(mapping) switch
        {
            "integer" => "int",
            "numeric" => "decimal",
            "bool" or "boolean" => "tinyint",
            var name => name,
        };

        var size = mapping.Size ?? property.GetMaxLength();
        var precision = mapping.Precision ?? property.GetPrecision();
        var scale = mapping.Scale ?? property.GetScale();
        var time = MySqlGraphIdentityFacts.TemporalPrecision(mapping);

        // WHY: The pinned Guid binary mapping declares binary(16) while its optional Size remains unset.
        var lengthMatches = size is not null
            ? column.Length == size
            : StringComparer.OrdinalIgnoreCase.Equals(column.ColumnType, mapping.StoreType);

        return column.Nullable == nullable
            && StringComparer.OrdinalIgnoreCase.Equals(column.DataType, type)
            && column.ColumnType.Contains("unsigned", StringComparison.OrdinalIgnoreCase)
            == mapping.StoreType.Contains("unsigned", StringComparison.OrdinalIgnoreCase)
            && (type is not ("char" or "varchar" or "binary" or "varbinary") || lengthMatches)
            && (type != "decimal"
                || ((precision is null || column.Precision == precision)
                    && (scale is null || column.Scale == scale)))
            && (time is null || column.TimePrecision == time)
            && (type is not ("enum" or "set")
                || (column.FiniteMembers is { } members
                    && MySqlGraphFiniteTextFacetReader.EquivalentMembers(mapping.StoreType, type == "set", members)));
    }

    internal static bool SameRepresentation(
        Column first,
        Column second
    ) => (IsFinite(first) || IsFinite(second)
            ? SameFiniteMembers(first, second)
            : StringComparer.OrdinalIgnoreCase.Equals(first.ColumnType, second.ColumnType))
        && StringComparer.OrdinalIgnoreCase.Equals(first.CharacterSet, second.CharacterSet)
        && StringComparer.OrdinalIgnoreCase.Equals(first.Collation, second.Collation);

    private static bool SameFiniteMembers(
        Column first,
        Column second
    )
    {
        if (!StringComparer.OrdinalIgnoreCase.Equals(first.DataType, second.DataType)
            || first.FiniteMembers is not { } left
            || second.FiniteMembers is not { } right
            || left.Count != right.Count)
        {
            return false;
        }

        // WHY: SameFiniteMembers keeps the existing first-match or first-failure exit while walking left.
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < left.Count; index++)
        {
            if (!StringComparer.Ordinal.Equals(left[index], right[index]))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Checks a column against its own captured declaration, never another family's source type.</summary>
    internal static bool MatchesDeclaredColumn(
        Column column,
        IProperty property,
        GraphNativePropertyFacts expected
    )
    {
        if (!MatchesMappedColumn(column, property, expected.IsNullable)
            || (expected.Collation is { } collation
                && !StringComparer.OrdinalIgnoreCase.Equals(column.Collation, collation))
            || (expected.CharacterSet is { } characterSet
                && !StringComparer.OrdinalIgnoreCase.Equals(column.CharacterSet, characterSet.Value)))
        {
            return false;
        }

        var type = MySqlGraphIdentityFacts.ScalarTypeNameBase(property.GetRelationalTypeMapping());

        if (type is "bit")
        {
            var mapping = property.GetRelationalTypeMapping();
            var width = mapping.Size ?? MySqlGraphIdentityFacts.DeclaredSize(mapping.StoreType);

            return width is not null && MySqlGraphIdentityFacts.DeclaredSize(column.ColumnType) == width;
        }

        // WHY: Capacity alone cannot establish an ENUM/SET domain. Label spelling, case and
        // declaration order remain significant even when a private family uses VARCHAR instead.
        return type is not ("enum" or "set")
            || (expected.ColumnType is { } declaration
                && column.FiniteMembers is { } members
                && MySqlGraphFiniteTextFacetReader.EquivalentMembers(declaration, type == "set", members));
    }
}
