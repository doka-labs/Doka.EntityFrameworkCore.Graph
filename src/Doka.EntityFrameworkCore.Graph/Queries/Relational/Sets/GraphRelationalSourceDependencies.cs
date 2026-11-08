namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Owns actual entity and query-root dependency discovery for read and source inquiry.</summary>
internal sealed class GraphRelationalSourceDependencies : ExpressionVisitor
{
    private readonly HashSet<IEntityType> _entities;
    private readonly IModel _model;
    private readonly Func<Expression, bool>? _ownsRoot;

    public GraphRelationalSourceDependencies(
        IModel model,
        Func<Expression, bool>? ownsRoot = null
    )
    {
        _model = model;
        _ownsRoot = ownsRoot;
        _entities = [];
    }

    internal IReadOnlyList<IEntityType> Entities => _entities.ToArray();

    /// <summary>Collects the same actual Host root and recursive EF filters without Graph participation.</summary>
    internal static IReadOnlyList<IEntityType> CollectHostSource(
        GraphSourceDescriptor source
    )
    {
        var visitor = new GraphRelationalSourceDependencies(source.Metadata.Model);
        visitor.Add(source.Metadata);

        return visitor.Entities;
    }

    /// <summary>Collects the same actual source and global-filter roots for protection inquiry.</summary>
    internal static IReadOnlyList<IEntityType> CollectSource(
        GraphSourceDescriptor source
    )
    {
        var visitor = new GraphRelationalSourceDependencies(source.Metadata.Model);
        visitor.Add(source.Metadata);

        // WHY: Visit source-filter expressions directly from the indexed role description.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < source.Roles.Count; index++)
        {
            var role = source.Roles[index];

            if (role.Kind is GraphRoleKind.SourceFilter)
            {
                visitor.Visit(role.Expression);
            }
        }

        return visitor.Entities;
    }

    internal void AddType(
        Type type
    )
    {
        foreach (var entity in _model
            .GetEntityTypes()
            .Where(entity => entity.ClrType == type))
        {
            Add(entity);
        }
    }

    internal void Add(
        IEntityType entity
    )
    {
        if (!_entities.Add(entity))
        {
            return;
        }

        for (var type = entity; type is not null; type = type.BaseType)
        {
            foreach (var filter in type.GetDeclaredQueryFilters())
            {
                Visit(filter.Expression);
            }
        }
    }

    protected override Expression VisitMember(
        MemberExpression node
    )
    {
        if (DbSetElement(node.Type) is { } element)
        {
            Add(ResolveRoot(element));
        }
        else if (typeof(IQueryable).IsAssignableFrom(node.Type))
        {
            throw UnresolvedRoot();
        }

        if (node.Expression is { } owner)
        {
            foreach (var entity in _model
                .GetEntityTypes()
                .Where(entity => entity.ClrType == owner.Type))
            {
                if (entity.FindNavigation(node.Member.Name) is { } navigation)
                {
                    Add(navigation.TargetEntityType);
                }
                else if (entity.FindSkipNavigation(node.Member.Name) is { } skip)
                {
                    Add(skip.TargetEntityType);
                    Add(skip.JoinEntityType ?? throw UnresolvedRoot());
                }
            }
        }

        return base.VisitMember(node);
    }

    protected override Expression VisitMethodCall(
        MethodCallExpression node
    )
    {
        if (node.Method.DeclaringType == typeof(EF)
            && node.Method.Name == nameof(EF.Property))
        {
            if (node.Arguments[1] is not ConstantExpression { Value: string name })
            {
                throw UnresolvedRoot();
            }

            var receiver = node.Arguments[0];

            while (receiver is UnaryExpression { NodeType: ExpressionType.Convert } converted)
            {
                receiver = converted.Operand;
            }

            foreach (var entity in _model
                .GetEntityTypes()
                .Where(entity => entity.ClrType == receiver.Type))
            {
                if (entity.FindNavigation(name) is { } navigation)
                {
                    Add(navigation.TargetEntityType);
                }
                else if (entity.FindSkipNavigation(name) is { } skip)
                {
                    Add(skip.TargetEntityType);
                    Add(skip.JoinEntityType ?? throw UnresolvedRoot());
                }
            }
        }
        else if (node.Method is { IsGenericMethod: true, Name: nameof(DbContext.Set) }
            && node.Method.DeclaringType == typeof(DbContext))
        {
            var type = node
                .Method
                .GetGenericArguments()[0];

            if (node.Arguments.Count == 0)
            {
                Add(ResolveRoot(type));
            }
            else if (node.Arguments[0] is ConstantExpression { Value: string name })
            {
                Add(ResolveRoot(type, name));
            }
            else
            {
                throw UnresolvedRoot();
            }
        }
        else if (typeof(IQueryable).IsAssignableFrom(node.Type)
            && node.Method.DeclaringType != typeof(Queryable)
            && node.Method.DeclaringType != typeof(EntityFrameworkQueryableExtensions))
        {
            // WHY: An opaque query factory or raw-SQL root can read tables absent
            // from its result entity metadata. Never infer its isolation from that type.
            throw UnresolvedRoot();
        }

        return base.VisitMethodCall(node);
    }

    protected override Expression VisitConstant(
        ConstantExpression node
    )
    {
        if (typeof(IQueryable).IsAssignableFrom(node.Type))
        {
            // WHY: Queryable.Expression is a Host callback for an arbitrary captured provider.
            // Do not inspect it or infer a protected table from its declared element type.
            throw UnresolvedRoot();
        }

        return base.VisitConstant(node);
    }

    protected override Expression VisitExtension(
        Expression node
    )
    {
        // WHY: Only a live producer's exact published root receipt can exempt its private
        // workspace from Host dependency discovery; arbitrary SQL roots remain unqualified.
        if (_ownsRoot?.Invoke(node) is true)
        {
            return node;
        }

        if (node is EntityQueryRootExpression root)
        {
            if (root.GetType() != typeof(EntityQueryRootExpression))
            {
                throw UnresolvedRoot();
            }

            if (!ReferenceEquals(root.EntityType.Model, _model))
            {
                throw UnresolvedRoot();
            }

            Add(ResolveRoot(root.EntityType.ClrType, root.EntityType.Name));

            return node;
        }

        if (node is QueryRootExpression)
        {
            // WHY: A scalar SqlQuery root can read arbitrary Host tables just like FromSql.
            // Only an exact live producer receipt above can qualify Graph's closed scalar relation.
            throw UnresolvedRoot();
        }

        return base.VisitExtension(node);
    }

    private IEntityType ResolveRoot(
        Type type,
        string? name = null
    )
    {
        if (name is not null)
        {
            var named = _model.FindEntityType(name);

            return named is not null && named.ClrType == type
                ? named
                : throw UnresolvedRoot();
        }

        IEntityType? found = null;

        foreach (var entity in _model.GetEntityTypes())
        {
            if (entity.ClrType != type
                || entity.HasSharedClrType)
            {
                continue;
            }

            if (found is not null)
            {
                throw UnresolvedRoot();
            }

            found = entity;
        }

        return found ?? throw UnresolvedRoot();
    }

    private static Type? DbSetElement(
        Type type
    )
    {
        for (var current = type; current is not null; current = current.BaseType)
        {
            if (current.IsGenericType
                && current.GetGenericTypeDefinition() == typeof(DbSet<>))
            {
                return current
                    .GetGenericArguments()[0];
            }
        }

        return null;
    }

    private static GraphQueryException UnresolvedRoot() => new(
        GraphQueryFailureReason.QualificationUndetermined,
        "A consumed query root has no unambiguous mapped table dependency proof.");
}
