namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Shares narrow role expressions without transferring query or mutation authority.</summary>
internal static class GraphRelationalFeatureProjection
{
    /// <summary>Preserves mapped missing values and the selected declaration's exact typed read.</summary>
    internal static Expression Read(
        GraphRoleDescriptor role,
        Expression row
    )
    {
        var value = role.Expression is { } expression
            ? GraphRelationalProjection.Apply(expression, row)
            : role.Constant is { } constant
                ? Expression.Constant(constant.Value, constant.ValueType)
                : role.Properties.Count == 1
                    ? GraphRelationalProjection.Property(row, role.Properties[0])
                    : throw new GraphMappingException(
                        GraphMappingFailureReason.InvalidManifest,
                        "A selected scalar feature role has no effective read binding.");

        if (role.Kind is GraphRoleKind.CostRead or GraphRoleKind.DurationRead or GraphRoleKind.DurationConstant
            && value.Type.IsValueType
            && Nullable.GetUnderlyingType(value.Type) is null)
        {
            // WHY: Lifting the final typed projection preserves a database NULL as missing instead of zero.
            value = Expression.Convert(value, typeof(Nullable<>).MakeGenericType(value.Type));
        }

        return value;
    }
}
