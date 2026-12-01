namespace Doka.EntityFrameworkCore.Graph;

internal static class GraphCostQualificationRules
{
    internal static GraphRoleDescriptor? Role(
        GraphSourceDescriptor source,
        string name,
        Type type,
        bool signed
    ) => source.Roles.SingleOrDefault(role => role.Kind is GraphRoleKind.CostRead
        && string.Equals(role.Name, name, StringComparison.Ordinal)
        && role.ValueType == type
        && role.Flags.HasFlag(GraphRoleFlags.Signed) == signed);

    internal static GraphSupport Inspect(
        GraphModelDescriptor descriptor,
        string name,
        Type type,
        bool signed,
        bool writable = false
    )
    {
        var edges = descriptor
            .Sources
            .Where(source => source.Kind is GraphSourceKind.Edge)
            .ToArray();

        var mapped = (type == typeof(long) || type == typeof(decimal))
            && edges.Length > 0
            && (writable
                ? edges.Any(Writable)
                : edges.Any(Readable));

        return mapped
            ? GraphSupport.Supported
            : new GraphSupport(
                GraphSupportStatus.Unsupported,
                [
                    new GraphSupportRequirement(
                        writable
                            ? "MappedWritableCostRoleRequired"
                            : "MappedCostRoleRequired"),
                ]);

        bool Writable(
            GraphSourceDescriptor source
        ) => Readable(source)
            && source.Roles.Any(role => role.Kind is GraphRoleKind.CostWrite
                && string.Equals(role.Name, name, StringComparison.Ordinal)
                && role.ValueType == type
                && role.Properties.Count == 1);

        bool Readable(
            GraphSourceDescriptor source
        ) => Role(source, name, type, signed) is not null;
    }
}
