namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphModelCompiler
{
    private static IConventionProperty BindProperty(
        GraphBoundSource source,
        GraphPropertySelection selection
    ) => BindProperty(source.EntityType, selection);

    private static IConventionProperty BindProperty(
        IConventionEntityType entity,
        GraphPropertySelection selection
    )
    {
        if (selection.EntityType != entity.ClrType)
        {
            throw new GraphMappingException(
                GraphMappingFailureReason.UnmappedProperty,
                "A selected graph property belongs to a different mapped source.");
        }

        var body = StripConvert(selection.Expression?.Body);
        var property = (selection.PropertyName, body) switch
        {
            ({ } name, _) => entity.FindProperty(name),
            (null, MemberExpression member) when member.Expression == selection.Expression?.Parameters[0]
                => entity
                    .GetProperties()
                    .FirstOrDefault(item => item.PropertyInfo == member.Member
                        || item.FieldInfo == member.Member)
                ?? entity.FindProperty(member.Member.Name),
            (null, MethodCallExpression call) when call.Method.DeclaringType == typeof(EF)
                && call.Method.Name == nameof(EF.Property)
                && call.Arguments.Count == 2
                && GraphExpressionProperties.IsSourceParameter(call.Arguments[0], selection.Expression?.Parameters[0])
                && call.Arguments[1] is ConstantExpression { Value: string propertyName }
                => entity.FindProperty(propertyName),
            _ => null,
        };

        if (property is null)
        {
            throw new GraphMappingException(
                GraphMappingFailureReason.UnmappedProperty,
                $"The graph role must select one existing mapped property of '{entity.Name}'.");
        }

        if (property.ClrType != selection.ValueType
            && Nullable.GetUnderlyingType(selection.ValueType) != property.ClrType)
        {
            throw new GraphMappingException(
                GraphMappingFailureReason.CanonicalKeyTypeMismatch,
                $"Property '{entity.Name}.{property.Name}' has a different mapped CLR value type.");
        }

        GraphModelValidator.ValidateSelectedMapping(property);

        return property;
    }

    private static GraphBoundKey? BindKey(
        GraphBoundSource source,
        GraphSelection? selection
    ) => BindKey(source.EntityType, selection);

    private static GraphBoundKey? BindKey(
        IConventionEntityType entity,
        GraphSelection? selection
    )
    {
        if (selection is null)
        {
            return null;
        }

        return selection switch
        {
            GraphPropertySelection propertySelection => BindPropertyKey(entity, selection, propertySelection),
            GraphComponentSelection components => BindComponentKey(entity, selection, components),
            _ => throw new GraphMappingException("This role requires a mapped value or explicit component selection."),
        };
    }

    private static GraphBoundKey BindPropertyKey(
        IConventionEntityType entity,
        GraphSelection selection,
        GraphPropertySelection propertySelection
    )
    {
        var property = BindProperty(entity, propertySelection);
        var parameter = Expression.Parameter(entity.ClrType, "row");
        var read = propertySelection.Expression
            ?? Expression.Lambda(
                Expression.Call(
                    typeof(EF),
                    nameof(EF.Property),
                    [property.ClrType],
                    parameter,
                    Expression.Constant(property.Name)),
                parameter);

        return new GraphBoundKey(
            selection.ValueType,
            Array.AsReadOnly([property]),
            Array.AsReadOnly(new IReadOnlyList<string>[] { Array.Empty<string>() }),
            selection,
            Read: read);
    }

    // WHY: Literal key components carry the CLR types of their EF Core properties; EF Core and ADO.NET exchange them
    // as object.
    private static GraphBoundKey BindComponentKey(
        IConventionEntityType entity,
        GraphSelection selection,
        GraphComponentSelection components
    )
    {
        var properties = components
            .Components
            .OfType<GraphPropertySelection>()
            .Select(component => BindProperty(entity, component))
            .ToArray();

        if (properties
                .Distinct()
                .Count()
            != properties.Length)
        {
            throw new GraphMappingException("A graph identity cannot repeat the same native component.");
        }

        var paths = GraphKeyExpressionShape.ComponentPaths(components.Split.Body);
        var reads = components
            .Components
            .Select(component => component is GraphLiteralSelection literal
                ? Expression.Constant(literal.Literal.Value, literal.ValueType)
                : ((GraphPropertySelection)component).Expression!.Body)
            .ToArray();

        var body = new GraphComponentSubstitution(components.Compose.Parameters[0], paths, reads)
            .Visit(components.Compose.Body)!;

        var leaves = GraphKeyExpressionShape.Projection(components.Split.Body, components.Split.Parameters[0]);
        var canonicalPaths = leaves
            .Select(leaf => CanonicalMemberPath(leaf, components.Split.Parameters[0])
                ?? throw new GraphMappingException("A canonical component must use its declared key parameter."))
            .ToArray();

        var physicalIndex = 0;
        var boundComponents = components
            .Components
            .Select((component, index) =>
                new GraphBoundKeyComponent(
                    index,
                    canonicalPaths[index],
                    component.ValueType,
                    component is GraphLiteralSelection
                        ? null
                        : properties[physicalIndex++],
                    (component as GraphLiteralSelection)?.Literal))
            .ToArray();

        var input = Expression.Parameter(typeof(object[]), "components");
        var arguments = leaves
            .Select((leaf, index) => (Expression)Expression.Convert(
                Expression.ArrayIndex(input, Expression.Constant(index)),
                leaf.Type))
            .ToArray();

        var compose = new GraphComponentSubstitution(components.Compose.Parameters[0], paths, arguments)
            .Visit(components.Compose.Body)!;

        // WHY: Only boundary input decomposition uses a temporary leaf array. The row read
        // inlines native members directly into canonical construction, with no per-row array
        // or boxing. Anonymous TParts never needs activation in a generated model.
        return new GraphBoundKey(
            selection.ValueType,
            Array.AsReadOnly(properties),
            Array.AsReadOnly(canonicalPaths),
            selection,
            Read: Expression.Lambda(body, components.Parts.Parameters),
            Split: Expression.Lambda(
                Expression.NewArrayInit(
                    typeof(object),
                    leaves.Select(leaf => Expression.Convert(leaf, typeof(object)))),
                components.Split.Parameters),
            Compose: Expression.Lambda(compose, input),
            CanonicalComponents: Array.AsReadOnly(boundComponents));
    }
}
