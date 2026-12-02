namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Builds actual typed/shared EF roots and narrow server-side query composition.</summary>
internal static partial class MySqlGraphSourceQuery
{
    private static readonly ConditionalWeakTable<IEntityType, RootFactory> s_roots = new();

    // WHY: The EF Core or BCL member this mirrors declares object in its signature.
    private static readonly MethodInfo s_propertyMethod =
        ((MethodCallExpression)((Expression<Func<object, object>>)(row => EF.Property<object>(row, string.Empty)))
            .Body).Method.GetGenericMethodDefinition();

    internal static IQueryable Root(
        DbContext context,
        GraphSourceDescriptor source,
        GraphInstanceKey graphKey
    ) => Root(Root(context, source.Metadata), source, graphKey);

    /// <summary>Applies the same scope and source predicates to an actual preselected EF root.</summary>
    internal static IQueryable Root(
        IQueryable root,
        GraphSourceDescriptor source,
        GraphInstanceKey graphKey
    ) => SourceFilters(ScopeOnly(root, source, graphKey), source);

    /// <summary>Applies only the existing complete graph scope to an actual caller-owned EF root.</summary>
    internal static IQueryable ScopeOnly(
        IQueryable root,
        GraphSourceDescriptor source,
        GraphInstanceKey graphKey
    )
    {
        var row = Expression.Parameter(source.Metadata.ClrType, "row");
        Expression predicate = Expression.Constant(true);

        if (source.GraphKey is { } scope)
        {
            predicate = MySqlGraphProjection.EqualComponents(
                scope,
                row,
                graphKey.Split(scope));
        }

        return Where(root, Expression.Lambda(predicate, row));
    }

    /// <summary>Applies only declared source filters to an actual caller-owned EF root.</summary>
    internal static IQueryable SourceFilters(
        IQueryable root,
        GraphSourceDescriptor source
    )
    {
        var row = Expression.Parameter(source.Metadata.ClrType, "sourceFilter");
        Expression predicate = Expression.Constant(true);

        // WHY: SourceFilters folds source.Roles operands into the native expression tree in their current order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < source.Roles.Count; index++)
        {
            var role = source.Roles[index];

            if (role.Kind is GraphRoleKind.SourceFilter
                && role.Expression is { } filter)
            {
                predicate = Expression.AndAlso(predicate, MySqlGraphProjection.Apply(filter, row));
            }
        }

        return Where(root, Expression.Lambda(predicate, row));
    }

    /// <summary>Retains virtual graph coordinates when the mapped scope is already natively bounded.</summary>
    internal static IQueryable LiteralScope(
        IQueryable root,
        GraphSourceDescriptor source,
        GraphInstanceKey graphKey
    )
    {
        if (source.GraphKey is not { } key
            || key.Components.All(component => component.Literal is null))
        {
            return root;
        }

        var values = graphKey.Split(key);

        if (values.Length != key.Components.Count)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.InvalidRequest,
                "The complete key does not match its declared canonical coordinate count.");
        }

        var row = Expression.Parameter(source.Metadata.ClrType, "literalScope");
        Expression predicate = Expression.Constant(true);

        for (var index = 0; index < key.Components.Count; index++)
        {
            var component = key.Components[index];

            if (component.Literal is not { } literal)
            {
                continue;
            }

            predicate = Expression.AndAlso(
                predicate,
                MySqlGraphProjection.EqualLiterals(
                    Expression.Constant(literal.Value, component.ClrType),
                    MySqlGraphProjection.Parameter(values[index], component.ClrType)));
        }

        return Where(root, Expression.Lambda(predicate, row));
    }

    internal static IQueryable Root(
        DbContext context,
        IEntityType metadata
    ) => s_roots
        .GetValue(metadata, static entity => new RootFactory(entity))
        .Create(context);
}
