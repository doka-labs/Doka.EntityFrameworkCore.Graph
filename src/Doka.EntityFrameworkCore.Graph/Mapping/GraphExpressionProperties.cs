namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Collects actual mapped expression inputs for convention and finalized source metadata.</summary>
internal sealed class GraphExpressionProperties : ExpressionVisitor
{
    private readonly ParameterExpression _parameter;
    private readonly IReadOnlyEntityType _source;

    public GraphExpressionProperties(
        IReadOnlyEntityType source,
        ParameterExpression parameter
    )
    {
        _source = source;
        _parameter = parameter;
        Properties = [];
    }

    /// <summary>Gets the transient unique property inputs without compiling or invoking the expression.</summary>
    internal List<IReadOnlyProperty> Properties { get; }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    /// <summary>Allows EF.Property's object argument without accepting a different source parameter.</summary>
    internal static bool IsSourceParameter(
        Expression expression,
        ParameterExpression? candidate
    ) => expression == candidate
        || (expression is UnaryExpression
            {
                NodeType: ExpressionType.Convert, Method: null, Type: var target, Operand: var operand,
            }
            && target == typeof(object)
            && operand == candidate);

    /// <inheritdoc />
    protected override Expression VisitMember(
        MemberExpression node
    )
    {
        if (node.Expression is { } expression
            && TryEntity(expression, out var entity))
        {
            var property = entity
                    .GetProperties()
                    .FirstOrDefault(item => item.PropertyInfo == node.Member
                        || item.FieldInfo == node.Member)
                ?? entity.FindProperty(node.Member.Name);

            if (property is not null)
            {
                Add(property);
            }
            else if (!Navigation(entity, node.Member.Name, out _, out _))
            {
                throw new GraphMappingException(
                    GraphMappingFailureReason.UnmappedProperty,
                    $"Expression member '{entity.Name}.{node.Member.Name}' is not mapped.");
            }
        }

        return base.VisitMember(node);
    }

    /// <inheritdoc />
    protected override Expression VisitMethodCall(
        MethodCallExpression node
    )
    {
        if (node.Method.DeclaringType == typeof(EF)
            && node.Method.Name == nameof(EF.Property)
            && node.Arguments[1] is ConstantExpression { Value: string name }
            && TryEntity(node.Arguments[0], out var entity))
        {
            if (entity.FindProperty(name) is { } property)
            {
                if (property.ClrType != node.Type)
                {
                    throw new GraphMappingException(
                        GraphMappingFailureReason.CanonicalKeyTypeMismatch,
                        "An EF.Property expression must use the actual mapped CLR type.");
                }

                Add(property);
            }
            else if (!Navigation(entity, name, out _, out _))
            {
                throw new GraphMappingException(
                    GraphMappingFailureReason.UnmappedProperty,
                    $"Expression property '{entity.Name}.{name}' is not mapped.");
            }
        }

        return base.VisitMethodCall(node);
    }

    private bool TryEntity(
        Expression expression,
        out IReadOnlyEntityType entity
    )
    {
        if (IsSourceParameter(expression, _parameter))
        {
            entity = _source;

            return true;
        }

        var (owner, name) = expression switch
        {
            MemberExpression member => (member.Expression, member.Member.Name),
            MethodCallExpression call when call.Method.DeclaringType == typeof(EF)
                && call.Method.Name == nameof(EF.Property)
                && call.Arguments[1] is ConstantExpression { Value: string propertyName }
                => (call.Arguments[0], propertyName),
            _ => (null, null),
        };

        if (owner is not null
            && name is not null
            && TryEntity(owner, out var declaring)
            && Navigation(declaring, name, out var target, out var collection)
            && !collection)
        {
            entity = target;

            return true;
        }

        entity = _source;

        return false;
    }

    private bool Navigation(
        IReadOnlyEntityType declaring,
        string name,
        out IReadOnlyEntityType target,
        out bool collection
    )
    {
        if (declaring.FindNavigation(name) is { } navigation)
        {
            AddRelationship(navigation.ForeignKey);
            target = navigation.TargetEntityType;
            collection = navigation.IsCollection;

            return true;
        }

        if (declaring.FindSkipNavigation(name) is { } skip)
        {
            if (skip.ForeignKey is { } foreignKey)
            {
                AddRelationship(foreignKey);
            }

            // WHY: Convention metadata can expose a skip navigation before its inverse is established.
            // ReSharper disable once ConditionalAccessQualifierIsNonNullableAccordingToAPIContract
            if (skip.Inverse?.ForeignKey is { } inverse)
            {
                AddRelationship(inverse);
            }

            target = skip.TargetEntityType;
            collection = skip.IsCollection;

            return true;
        }

        target = declaring;
        collection = false;

        return false;
    }

    private void AddRelationship(
        IReadOnlyForeignKey relationship
    )
    {
        // WHY: A navigation's local relationship can change source participation even when
        // its terminal scalar belongs to an explicitly covered foreign writer.
        foreach (var property in relationship.Properties.Concat(relationship.PrincipalKey.Properties))
        {
            Add(property);
        }
    }

    private void Add(
        IReadOnlyProperty property
    )
    {
        if (!Properties.Contains(property))
        {
            Properties.Add(property);
        }
    }
}
