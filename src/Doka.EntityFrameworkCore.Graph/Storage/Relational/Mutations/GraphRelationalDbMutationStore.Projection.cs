namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphRelationalDbMutationStore
{
    // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them as
    // object.
    /// <inheritdoc />
    internal override async ValueTask<IQueryable<object?[]>> ProjectHostSourceAsync(
        GraphSourceDescriptor source,
        Func<ParameterExpression, Func<GraphSourceDescriptor, IQueryable>, Expression[]> cells,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(cells);
        Validate(cancellationToken);
        RequireSource(source);
        RequireProtection();
        var closure = GraphSourceScope.RequiredSources(Binding.Descriptor, source);

        // WHY: Qualify each indexed projection dependency sequentially before constructing the protected root.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < closure.Count; index++)
        {
            RequireSource(closure[index]);
            await EnsureNativeDomainsAsync(closure[index], cancellationToken)
                .ConfigureAwait(false);
        }

        var root = ProtectedRoot(source);
        var parameter = Expression.Parameter(root.ElementType, "protectedOldHostRow");
        var projection = Expression.NewArrayInit(typeof(object), cells(parameter, ProtectedRoot));
        var query = GraphRelationalSourceQuery.Select<object?[]>(root, Expression.Lambda(projection, parameter));

        // WHY: Canonical principal lookup must retain each actual source's scope and filters.
        // Resolve only this frame's prepared domain markers; bare navigation projections or a
        // managed callback over materialized rows would change membership or reintroduce N+1 reads.
        var bound = GraphRelationalNativeGraphDomains.Bind(query, _nativeDomains);
        Validate(cancellationToken);

        return (IQueryable<object?[]>)bound;

        IQueryable ProtectedRoot(
            GraphSourceDescriptor requested
        )
        {
            // WHY: Search the indexed dependency closure for the exact requested source before exposing its root.
            // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
            for (var index = 0; index < closure.Count; index++)
            {
                if (ReferenceEquals(closure[index], requested))
                {
                    return Root(requested);
                }
            }

            throw Invariant("An old-Host projection requested a source outside its protected declared closure.");
        }
    }

    /// <summary>Recognizes only exact scalar roots produced by this live frame's native graph domains.</summary>
    private bool OwnsNativeProjectionRoot(
        Expression root
    ) => !_disposed && _nativeDomains?.KnownRoots.Contains(root) is true;

    // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them as
    // object.
    internal override async ValueTask<object?[]> ProjectAsync(
        GraphRelationalMutationRow row,
        IReadOnlyList<GraphRoleDescriptor> roles,
        CancellationToken cancellationToken
    )
    {
        Validate(cancellationToken);
        RequireSource(row.Source);
        var root = GraphRelationalSourceQuery.Root(Binding.Context, row.Source.Metadata);
        var table = Table(row.Source);
        root = Where(root, table.AddressValues(row));
        var parameter = Expression.Parameter(root.ElementType, "protectedRoleRow");
        var values = new Expression[roles.Count];

        for (var index = 0; index < values.Length; index++)
        {
            values[index] = Expression.Convert(
                GraphRelationalFeatureProjection.Read(roles[index], parameter),
                typeof(object));
        }

        var projection = Expression.NewArrayInit(typeof(object), values);
        var query = GraphRelationalSourceQuery.Select<object?[]>(root, Expression.Lambda(projection, parameter));
        using var rows = await GraphRelationalRows<object?[]>
            .ReadAsync(query, Execution, 2, cancellationToken)
            .ConfigureAwait(false);

        Validate(cancellationToken);

        if (rows is null
            || rows.Count != 1
            || (rows.Capacity == 1
                && await query
                    .Take(2)
                    .CountAsync(cancellationToken)
                    .ConfigureAwait(false)
                != 1))
        {
            throw Invariant("A protected role projection lost its exact original physical row.");
        }

        Validate(cancellationToken);

        return rows[0];
    }
}
