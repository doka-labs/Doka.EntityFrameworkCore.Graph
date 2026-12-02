namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Applies Core scalar contracts independently of native source IO and finding presentation.</summary>
internal static class GraphConfiguredScalarValues
{
    internal static bool IsScalar(
        GraphRoleDescriptor role
    ) => role.Kind is GraphRoleKind.CostRead
            or GraphRoleKind.DurationConstant
            or GraphRoleKind.MinimumTransfer
            or GraphRoleKind.MaximumWait
            or GraphRoleKind.JourneyAvailabilityRule
            or GraphRoleKind.ValidityStart
            or GraphRoleKind.ValidityEnd
        || (role.Kind is GraphRoleKind.DurationRead or GraphRoleKind.ValidityPresence
            && (role.Flags & GraphRoleFlags.Multiple) == 0);

    // WHY: A mapped column value carries the CLR type of its EF Core property; EF Core and ADO.NET exchange it as
    // object.
    internal static void Validate(
        GraphRoleDescriptor role,
        object? value
    )
    {
        switch (role.Kind)
        {
            case GraphRoleKind.CostRead when role.ValueType == typeof(long):
                _ = GraphCostRules.Cost<long, ExactInteger, GraphLongCostArithmetic>(
                    value is not null,
                    ((long?)value).GetValueOrDefault(),
                    (role.Flags & GraphRoleFlags.Signed) == 0);

                break;
            case GraphRoleKind.CostRead when role.ValueType == typeof(decimal):
                _ = GraphCostRules.Cost<decimal, ExactDecimal, GraphDecimalCostArithmetic>(
                    value is not null,
                    ((decimal?)value).GetValueOrDefault(),
                    (role.Flags & GraphRoleFlags.Signed) == 0);

                break;
            case GraphRoleKind.DurationConstant or GraphRoleKind.DurationRead:
                _ = GraphDurationArithmetic.ConstantTicks(
                    value is null
                        ? throw new GraphDurationException(GraphDurationFailureReason.MissingDuration)
                        : (TimeSpan)value);

                break;
            case GraphRoleKind.MinimumTransfer or GraphRoleKind.MaximumWait:
                GraphJourneyValueRules.ValidateOptionalNonnegative((TimeSpan?)value, "value");
                break;
            case GraphRoleKind.JourneyAvailabilityRule when value is not null:
                GraphJourneyValueRules.ValidateAvailabilityRule((GraphEdgeAvailabilityRule)value, "value");

                break;
        }
    }
}
