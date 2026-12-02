namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphModelValidator
{
    private static void ValidateWindow(
        GraphBoundDefinition definition,
        GraphBoundSource source
    )
    {
        var window = source.Declaration.Window!;
        var count = (window.NodeKey is null
                ? 0
                : 1)
            + (window.EdgeKey is null
                ? 0
                : 1)
            + (window.RuleKey is null
                ? 0
                : 1);

        if (count != 1
            || window.Start is null
            || window.End is null
            || source.Owner is null)
        {
            throw new GraphMappingException(
                "An interval row requires one complete owner role and both boundary roles.");
        }

        var expected = source.Owner.Kind switch
        {
            GraphSourceKind.Node or GraphSourceKind.HostNode => definition.NodeKeyType,
            GraphSourceKind.Edge => definition.EdgeKeyType,
            GraphSourceKind.Recurrence => source.Owner.Declaration.Recurrence?.RuleKey?.ValueType,
            _ => null,
        };

        var actual = source.Owner.Kind switch
        {
            GraphSourceKind.Node or GraphSourceKind.HostNode => window.NodeKey,
            GraphSourceKind.Edge => window.EdgeKey,
            GraphSourceKind.Recurrence => window.RuleKey,
            _ => null,
        };

        ValidateOwner(source, actual, expected);
    }

    private static void ValidateRecurrence(
        GraphBoundDefinition definition,
        GraphBoundSource source
    )
    {
        var recurrence = source.Declaration.Recurrence!;

        if (recurrence.Read is null
            || recurrence.RuleKey is null
            || source.Owner is null
            || recurrence.NodeKey is null == recurrence.EdgeKey is null)
        {
            throw new GraphMappingException(
                "A recurrence requires its structured read, rule identity, and one owner identity.");
        }

        ValidateOwner(
            source,
            source.Owner.Kind is GraphSourceKind.Edge
                ? recurrence.EdgeKey
                : recurrence.NodeKey,
            source.Owner.Kind is GraphSourceKind.Edge
                ? definition.EdgeKeyType
                : definition.NodeKeyType);

        var rule = source.Roles.Single(role => role.Kind is GraphRoleKind.RecurrenceRuleKey);

        if (rule.Properties.Any(property => property.IsNullable))
        {
            Canonical("A recurrence identity cannot contain nullable native components.");
        }

        if (recurrence.ClearDeleteRow
            && recurrence.ClearAssignments.Count != 0)
        {
            throw new GraphMappingException("A recurrence clear action cannot both delete and update the row.");
        }

        if (recurrence.ClearDeleteRow
            && definition.Sources.Any(other => other.EntityType == source.EntityType
                && other.Kind is GraphSourceKind.Edge
                    or GraphSourceKind.Node
                    or GraphSourceKind.HostNode
                    or GraphSourceKind.Instance))
        {
            throw new GraphMappingException(
                GraphMappingFailureReason.ProtectedWrite,
                "Clearing an embedded recurrence cannot delete its authoritative graph row.");
        }
    }

    private static void ValidateSection(
        GraphBoundDefinition definition,
        GraphBoundSource source
    )
    {
        var section = source.Declaration.DurationSection!;

        if (source.Owner?.Kind is not GraphSourceKind.Edge
            || section.EdgeKey is null
            || section.Start is null
            || section.End is null
            || section.Kind is null
            || section.BaseDuration is null)
        {
            throw new GraphMappingException(
                "A duration section requires an edge owner, bounds, kind, and base duration.");
        }

        ValidateOwner(source, section.EdgeKey, definition.EdgeKeyType);
        var linear = (section.Origin is null
                ? 0
                : 1)
            + (section.ChangeTicks is null
                ? 0
                : 1)
            + (section.ElapsedTicks is null
                ? 0
                : 1);

        if (linear is not (0 or 3))
        {
            throw new GraphMappingException(
                "Linear duration roles must supply the origin and both exact rate components.");
        }
    }

    private static void ValidateOwner(
        GraphBoundSource source,
        GraphSelection? owner,
        Type? expected
    )
    {
        if (owner is null
            || expected is null
            || owner.ValueType != expected)
        {
            Canonical("A feature row must use its enclosing owner's complete canonical key type.");
        }

        var role = source.Roles.Single(item => item.Kind is GraphRoleKind.WindowNodeOwner
            or GraphRoleKind.WindowEdgeOwner
            or GraphRoleKind.WindowRuleOwner
            or GraphRoleKind.RecurrenceNodeOwner
            or GraphRoleKind.RecurrenceEdgeOwner
            or GraphRoleKind.DurationEdgeOwner);

        if (role.Properties.Any(property => property.IsNullable))
        {
            Canonical("A feature owner identity cannot contain nullable native components.");
        }
    }

    internal static void ValidateValidity(
        GraphValidityDeclaration validity
    )
    {
        if (validity.IsMultiple)
        {
            if (validity.Start is not null
                || validity.End is not null
                || validity.Presence is not null
                || validity.Windows.Count + validity.Recurrences.Count == 0)
            {
                throw new GraphMappingException(
                    "Multiple availability requires explicit row sources and no single-interval roles.");
            }
        }
        else if (validity.Start is null
            || validity.End is null
            || validity.Windows.Count != 0
            || validity.Recurrences.Count != 0)
        {
            throw new GraphMappingException(
                "Single availability requires both boundaries; row sources require MultipleIntervals.");
        }
    }

    internal static void ValidateCost(
        GraphCostDeclaration cost
    )
    {
        if (cost.Read is null == cost.Constant is null
            || (cost.CostType != typeof(long) && cost.CostType != typeof(decimal)))
        {
            throw new GraphMappingException("A cost role requires one explicit long or decimal read or constant.");
        }

        // WHY: Reuse the declaration layer's shared core-backed sign check after type erasure.
        if (cost.Constant?.UntypedValue is long integer)
        {
            GraphCostConstant.Validate(integer, cost.IsSigned);
        }
        else if (cost.Constant?.UntypedValue is decimal number)
        {
            GraphCostConstant.Validate(number, cost.IsSigned);
        }
    }

    internal static void ValidateDuration(
        GraphDurationDeclaration duration
    )
    {
        var complete = duration.Form switch
        {
            GraphDurationForm.Constant => duration.Constant is not null
                && duration.Read is null
                && duration.Segments.Count == 0,
            GraphDurationForm.Edge => duration.Read is not null
                && duration.Constant is null
                && duration.Segments.Count == 0,
            GraphDurationForm.Segments => duration.Segments.Count != 0
                && duration.Constant is null
                && duration.Read is null
                && duration.Write is null,
            _ => false,
        };

        if (!complete)
        {
            throw new GraphMappingException(
                "A duration role must select one complete constant, edge, or section form.");
        }

        if (duration.Constant is { } constant)
        {
            _ = GraphDurationArithmetic.ConstantTicks(constant);
        }
    }

    internal static IConventionNavigation? ValidateProjection(
        GraphBoundSource source,
        GraphEntityProjectionDeclaration projection
    )
    {
        var body = GraphModelCompiler.StripConvert(projection.Expression.Body);

        if (body == projection.Expression.Parameters[0]
            && projection.EntityType == source.EntityType.ClrType)
        {
            return null;
        }

        if (body is not MemberExpression member
            || member.Expression != projection.Expression.Parameters[0]
            || source.EntityType.FindNavigation(member.Member.Name) is not { IsCollection: false } navigation
            || navigation.TargetEntityType.ClrType != projection.EntityType)
        {
            throw new GraphMappingException(
                "A host projection must select the source entity or an existing reference navigation.");
        }

        if (navigation is { IsOnDependent: false, ForeignKey.IsUnique: false })
        {
            throw new GraphMappingException("An entity projection cannot select a collection relationship.");
        }

        // WHY: Host data projection does not create graph participation. Even a host entity
        // participating in another graph keeps its existing FK and ordinary EF query filters.
        return navigation;
    }
}
