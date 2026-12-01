namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphRelationalIdentityResolution<TGraphKey, TNodeKey, TEdgeKey>
{
    private sealed class DependencyVisitor : ExpressionVisitor
    {
        private readonly HashSet<IEntityType> _entities;
        private readonly IModel _model;

        public DependencyVisitor(
            IModel model,
            HashSet<IEntityType> entities
        )
        {
            _model = model;
            _entities = entities;
        }

        internal void AddType(
            Type clr
        )
        {
            foreach (var entity in _model.GetEntityTypes())
            {
                if (entity.ClrType == clr)
                {
                    _entities.Add(entity);
                }
            }
        }

        protected override Expression VisitExtension(
            Expression node
        )
        {
            if (node is EntityQueryRootExpression root)
            {
                _entities.Add(root.EntityType);

                return node;
            }

            return base.VisitExtension(node);
        }

        protected override Expression VisitMethodCall(
            MethodCallExpression node
        )
        {
            if (node.Method is { IsGenericMethod: true, Name: nameof(DbContext.Set) }
                && node.Method.DeclaringType == typeof(DbContext))
            {
                var clr = node
                    .Method
                    .GetGenericArguments()[0];

                var candidates = _model
                    .GetEntityTypes()
                    .Where(entity => entity.ClrType == clr)
                    .ToArray();

                if (node.Arguments is [ConstantExpression { Value: string name }])
                {
                    candidates = candidates
                        .Where(entity => entity.Name == name)

                        // WHY: Keep this eager materialization explicit instead of using a spread.
                        // ReSharper disable once UseCollectionExpression
                        .ToArray();
                }

                if (candidates.Length != 1)
                {
                    throw new GraphQueryException(
                        GraphQueryFailureReason.QualificationUndetermined,
                        "A method-selected population has no unique mapped dependency.");
                }

                _entities.Add(candidates[0]);
            }

            return base.VisitMethodCall(node);
        }

        protected override Expression VisitMember(
            MemberExpression node
        )
        {
            if (node.Type.IsGenericType
                && node.Type.GetGenericTypeDefinition() == typeof(DbSet<>))
            {
                var clr = node
                    .Type
                    .GetGenericArguments()[0];

                var candidates = _model
                    .GetEntityTypes()
                    .Where(entity => entity.ClrType == clr)
                    .ToArray();

                if (candidates.Length != 1)
                {
                    throw new GraphQueryException(
                        GraphQueryFailureReason.QualificationUndetermined,
                        "A captured population has no unique mapped dependency.");
                }

                _entities.Add(candidates[0]);
            }

            return base.VisitMember(node);
        }
    }
}
