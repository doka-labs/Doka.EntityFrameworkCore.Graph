namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Qualifies one complete finite native order tuple without prefixes or replacement identities.</summary>
internal static class GraphResultBasisOrderIndex
{
    internal static IReadOnlyList<string> Qualify(
        GraphRelationalInputProjectionLayout layout,
        IReadOnlyList<GraphQueryOrder> order,
        IReadOnlyList<DbColumn> native,
        Func<IReadOnlyList<GraphNativeValueFacts>, bool>? canIndex,
        Func<int, string> column
    )
    {
        if (canIndex is null
            || order.Count is < 1 or > 16
            || native.Count != layout.Mappings.Length)
        {
            return [];
        }

        var physical = new HashSet<int>();
        var facts = new List<GraphNativeValueFacts>();
        var fields = new List<string>();

        for (var index = 0; index < order.Count; index++)
        {
            var ordinal = layout.Ordinals[index + 1];
            var mapping = layout.Mappings[ordinal];
            var type = Nullable.GetUnderlyingType(mapping.ClrType) ?? mapping.ClrType;
            var orderType = Nullable.GetUnderlyingType(order[index].Key.ReturnType)
                ?? order[index].Key.ReturnType;

            // WHY: Every effective order expression is already one physical copied cell.
            // Its raw native ASC/DESC NULL placement matches the same full B-tree terms, including
            // nullable slots; no unrepresented CASE rank or CLR replacement order is introduced.
            if (native[ordinal].DataType != type
                || orderType != type
                || mapping.Converter is not null
                || (type != typeof(byte)
                    && type != typeof(sbyte)
                    && type != typeof(short)
                    && type != typeof(ushort)
                    && type != typeof(int)
                    && type != typeof(uint)
                    && type != typeof(long)
                    && type != typeof(ulong)))
            {
                return [];
            }

            if (physical.Add(ordinal))
            {
                facts.Add(GraphRelationalResultLookupLayout.Value(mapping, null));
                fields.Add(
                    column(ordinal)
                    + (order[index].Descending
                        ? " DESC"
                        : " ASC"));
            }
        }

        return canIndex(facts)
            ? fields
            : [];
    }
}
