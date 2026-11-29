namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Selects the exact or explicitly exploratory minimum-cost terminal.</summary>
[PublicAPI]
public enum CostQueryOperation
{
    /// <summary>Proves a complete minimum-cost outcome.</summary>
    Minimum,

    /// <summary>Permits a candidate and explicit incomplete proof after an eligible budget stop.</summary>
    ExploreMinimum,
}

// WHY: TCost binds the request to its cost type; executors infer their typed cost source from it.
// ReSharper disable UnusedTypeParameter
internal sealed class GraphCostRequest<TGraphKey, TNodeKey, TEdgeKey, TCost>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
    where TCost : struct

// ReSharper restore UnusedTypeParameter
{
    internal GraphCostRequest(
        GraphReadRequest<TGraphKey, TNodeKey, TEdgeKey> read,
        string name,
        bool signed,
        TNodeKey source,
        TNodeKey target,
        CostQueryOperation operation
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);

        if (!Enum.IsDefined(operation))
        {
            throw new ArgumentOutOfRangeException(nameof(operation));
        }

        Read = read;
        Name = name;
        Signed = signed;
        Source = source;
        Target = target;
        Operation = operation;
    }

    internal GraphReadRequest<TGraphKey, TNodeKey, TEdgeKey> Read { get; }
    internal string Name { get; }
    internal bool Signed { get; }
    internal TNodeKey Source { get; }
    internal TNodeKey Target { get; }
    private CostQueryOperation Operation { get; }
    internal bool Exploratory => Operation is CostQueryOperation.ExploreMinimum;
}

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
