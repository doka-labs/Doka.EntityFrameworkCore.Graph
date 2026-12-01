namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphRelationalProjection
{
    private static object?[] SnapshotComponents(
        GraphKeyDescriptor key,
        IReadOnlyList<object?> values
    )
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(values);

        if (key.Components.Count != values.Count)
        {
            throw new ArgumentException("A canonical key requires every declared coordinate.", nameof(values));
        }

        var components = new object?[values.Count];

        for (var index = 0; index < components.Length; index++)
        {
            var component = key.Components[index];
            components[index] = true switch
            {
                _ when component.Property is { } property => Snapshot(property.Metadata, values[index]),
                _ when component.NativeMapping is { } mapping => GraphHostProofValueSnapshots.Snapshot(
                        mapping.Comparer,
                        values[index])
                    ?? throw Invariant("A virtual key coordinate has no qualified native snapshot value."),
                _ => throw Invariant("A virtual key coordinate has no qualified native snapshot mapping."),
            };
        }

        return components;
    }

    /// <summary>Validates actual mapped scalar type/nullability before taking its shared detached snapshot.</summary>
    internal static object? Snapshot(
        IProperty property,
        object? value
    )
    {
        if ((value is null && !property.IsNullable)
            || (value is not null
                && !(Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType).IsInstanceOfType(value)))
        {
            throw new ArgumentException("A value differs from its actual mapped scalar type.");
        }

        return GraphHostProofValueSnapshots.Snapshot(property, value);
    }

    internal static Expression EqualComponents(
        GraphKeyDescriptor key,
        Expression row,
        IReadOnlyList<object?> values,
        Func<GraphKeyComponentDescriptor, Expression?>? virtualComparison = null
    )
    {
        if (key.Components.Count != values.Count)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.InvalidRequest,
                "The complete key does not match its declared canonical coordinate count.");
        }

        Expression result = Expression.Constant(true);

        for (var index = 0; index < key.Components.Count; index++)
        {
            var component = key.Components[index];
            var expected = Parameter(values[index], component.ClrType);

            // WHY: A virtual coordinate is its declared constant even when the remaining key
            // reads through a principal join. Marking that row expression would violate EF.Parameter.
            var equal = component.Literal is { } literal
                ? virtualComparison?.Invoke(component)
                ?? EqualLiterals(Expression.Constant(literal.Value, component.ClrType), expected)
                : Equal(Component(key, index, row), expected);

            result = Expression.AndAlso(result, equal);
        }

        return result;
    }

    /// <summary>Reads one source coordinate; virtual values never masquerade as host columns.</summary>
    internal static Expression Component(
        GraphKeyComponentDescriptor component,
        Expression row
    ) => component.Property is { } property
        ? Property(row, property)
        : Expression.Constant(component.Literal!.Value, component.ClrType);

    internal static Expression Component(
        GraphKeyDescriptor key,
        int index,
        Expression row
    ) => key.BindingKind is GraphEndpointBindingKind.PrincipalJoin
        ? GraphKeyExpressionShape.ReadComponent(ReadKey(key, row), key.Components[index].Path)
        : Component(key.Components[index], row);

    internal static RelationalTypeMapping NativeMapping(
        GraphKeyComponentDescriptor component,
        IRelationalTypeMappingSource mappings
    ) => component.NativeMapping
        ?? (component.NativeValue is { } native
            ? mappings.FindMapping(component.ClrType, native.ColumnType)
            : null)
        ?? throw new GraphQueryException(
            GraphQueryFailureReason.UnsupportedCombination,
            "A virtual canonical coordinate has no qualified native representation.");

    /// <summary>Compares two row-independent virtual operands using EF's native parameter translation.</summary>
    /// <remarks>Mapped row expressions must use <see cref="Equal" /> without parameter markers.</remarks>
    internal static Expression EqualLiterals(
        Expression left,
        Expression right
    )
    {
        // WHY: Both markers precede Equal so EF cannot fold its complete predicate using CLR
        // equality. Native type mapping and connection collation remain the provider's authority.
        return Equal(
            Expression.Call(s_parameterMarker.MakeGenericMethod(left.Type), left),
            Expression.Call(s_parameterMarker.MakeGenericMethod(right.Type), right));
    }

    internal static Expression Equal(
        Expression left,
        Expression right
    )
    {
        if (left.Type != right.Type)
        {
            if (Nullable.GetUnderlyingType(left.Type) == right.Type)
            {
                right = Expression.Convert(right, left.Type);
            }
            else if (Nullable.GetUnderlyingType(right.Type) == left.Type)
            {
                left = Expression.Convert(left, right.Type);
            }
            else
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.UnsupportedCombination,
                    "The mapped relationship components have incompatible native model types.");
            }
        }

        return Expression.Equal(left, right);
    }
}
