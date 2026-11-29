namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphModelCompiler
{
    private sealed class CanonicalComponentReorder : ExpressionVisitor
    {
        private readonly ParameterExpression _parameter;
        private readonly IReadOnlyList<int> _positions;

        public CanonicalComponentReorder(
            ParameterExpression parameter,
            IReadOnlyList<int> positions
        )
        {
            _parameter = parameter;
            _positions = positions;
        }

        protected override Expression VisitBinary(
            BinaryExpression node
        ) => node.NodeType is ExpressionType.ArrayIndex
            && node.Left == _parameter
            && node.Right is ConstantExpression { Value: int index }
                ? Expression.ArrayIndex(_parameter, Expression.Constant(_positions[index]))
                : base.VisitBinary(node);
    }

    /// <summary>Substitutes a declared parameter without compiling or invoking a host expression.</summary>
    private sealed class GraphParameterSubstitution : ExpressionVisitor
    {
        private readonly ParameterExpression _parameter;
        private readonly Expression _replacement;

        public GraphParameterSubstitution(
            ParameterExpression parameter,
            Expression replacement
        )
        {
            _parameter = parameter;
            _replacement = replacement;
        }

        protected override Expression VisitParameter(
            ParameterExpression node
        ) => node == _parameter
            ? _replacement
            : node;
    }

    /// <summary>Inlines canonical FK components when no principal lookup is needed.</summary>
    private sealed class GraphDirectEndpointRead : ExpressionVisitor
    {
        private readonly IReadOnlyList<IConventionProperty> _canonicalProperties;
        private readonly ParameterExpression _dependent;
        private readonly IReadOnlyList<IConventionProperty> _dependentProperties;
        private readonly ParameterExpression _principal;
        private readonly IConventionEntityType _principalEntity;

        public GraphDirectEndpointRead(
            IConventionEntityType principalEntity,
            ParameterExpression principal,
            ParameterExpression dependent,
            IReadOnlyList<IConventionProperty> canonicalProperties,
            IReadOnlyList<IConventionProperty> dependentProperties
        )
        {
            _principalEntity = principalEntity;
            _principal = principal;
            _dependent = dependent;
            _canonicalProperties = canonicalProperties;
            _dependentProperties = dependentProperties;
        }

        protected override Expression VisitMember(
            MemberExpression node
        )
        {
            if (node.Expression is { } owner
                && GraphExpressionProperties.IsSourceParameter(owner, _principal))
            {
                var property = _principalEntity
                        .GetProperties()
                        .FirstOrDefault(candidate =>
                            candidate.PropertyInfo == node.Member || candidate.FieldInfo == node.Member)
                    ?? _principalEntity.FindProperty(node.Member.Name);

                if (TryRead(property, node.Type) is { } read)
                {
                    return read;
                }
            }

            return base.VisitMember(node);
        }

        protected override Expression VisitMethodCall(
            MethodCallExpression node
        )
        {
            if (node.Method.DeclaringType == typeof(EF)
                && node.Method.Name == nameof(EF.Property)
                && GraphExpressionProperties.IsSourceParameter(node.Arguments[0], _principal)
                && node.Arguments[1] is ConstantExpression { Value: string name }
                && TryRead(_principalEntity.FindProperty(name), node.Type) is { } read)
            {
                return read;
            }

            return base.VisitMethodCall(node);
        }

        private Expression? TryRead(
            IConventionProperty? property,
            Type expectedType
        )
        {
            var position = property is null
                ? -1

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                : Array.IndexOf(_canonicalProperties.ToArray(), property);

            if (position < 0)
            {
                return null;
            }

            var mapped = _dependentProperties[position];
            Expression read = true switch
            {
                _ when mapped.PropertyInfo?.GetMethod is not null => Expression.Property(
                    _dependent,
                    mapped.PropertyInfo),
                _ when mapped.FieldInfo is { } field => Expression.Field(_dependent, field),
                _ => Expression.Call(
                    typeof(EF),
                    nameof(EF.Property),
                    [mapped.ClrType],
                    _dependent,
                    Expression.Constant(mapped.Name)),
            };

            if (read.Type == expectedType)
            {
                return read;
            }

            if (Nullable.GetUnderlyingType(read.Type) == expectedType
                && !mapped.IsNullable)
            {
                return Expression.Convert(read, expectedType);
            }

            throw new GraphMappingException(
                GraphMappingFailureReason.CanonicalKeyTypeMismatch,
                "A direct endpoint FK component differs from its canonical principal CLR value type.");
        }
    }

    /// <summary>Uses the declaration authority's exact member paths without guessing constructor inverses.</summary>
    private sealed class GraphComponentSubstitution : ExpressionVisitor
    {
        private readonly ParameterExpression _parameter;
        private readonly IReadOnlyList<string> _paths;
        private readonly IReadOnlyList<Expression> _replacements;

        public GraphComponentSubstitution(
            ParameterExpression parameter,
            IReadOnlyList<string> paths,
            IReadOnlyList<Expression> replacements
        )
        {
            _parameter = parameter;
            _paths = paths;
            _replacements = replacements;
        }

        public override Expression? Visit(
            Expression? node
        )
        {
            if (node is not null)
            {
                if (CanonicalMemberPath(node, _parameter) is { } members)
                {
                    var path = string.Join(".", members);

                    for (var index = 0; index < _paths.Count; index++)
                    {
                        if (StringComparer.Ordinal.Equals(_paths[index], path))
                        {
                            return _replacements[index];
                        }
                    }
                }
            }

            return base.Visit(node);
        }
    }
}
