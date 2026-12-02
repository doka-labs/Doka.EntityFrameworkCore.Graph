namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class GraphRelationalHostSourceBefore
{
    private async Task CaptureRowsAsync(
        int fieldCount,
        CancellationToken cancellationToken
    )
    {
        var projection = await _store
            .ProjectHostSourceAsync(
                Source,
                (row, roots) =>
                    ProjectCells(row, roots, fieldCount),
                cancellationToken)
            .ConfigureAwait(false);

        // WHY: Old principal identities and membership belong to this one native snapshot.
        // Project their complete scalar coordinates in SQL instead of issuing ReadKey per owner.
        await _stage
            .FillQueryAsync(projection, cancellationToken)
            .ConfigureAwait(false);

        await _stage
            .ForceDatabaseAsync(cancellationToken)
            .ConfigureAwait(false);

        // WHY: FirstOrDefault's default value is never proof that a principal exists. Reject
        // absent/ambiguous native joins before the Host delegate, using the projected cardinality.
        await foreach (var row in ReadAsync(cancellationToken)

            // WHY: ReadAsync already receives the same token;
            // keep the enumeration cancellation contract explicit.
            // ReSharper disable once RedundantWithCancellation
            .WithCancellation(cancellationToken)
            .ConfigureAwait(false))
        {
            row.Dispose();
        }
    }

    private Expression[] ProjectCells(
        ParameterExpression row,
        Func<GraphSourceDescriptor, IQueryable> roots,
        int fieldCount
    )
    {
        var cells = new Expression[fieldCount];
        Expression valid = Expression.Constant(true);

        for (var index = 0; index < _properties.Count; index++)
        {
            cells[index] = Expression.Convert(
                GraphRelationalProjection.Property(row, _properties[index]),
                typeof(object));
        }

        // WHY: Keep ordered index access to project retained canonical keys in their frozen key order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _keys.Count; index++)
        {
            var key = _keys[index];
            IQueryable? principalRoot = null;
            ParameterExpression? principalRow = null;
            var canonical = key.Key;

            if (key.Key.BindingKind is GraphEndpointBindingKind.PrincipalJoin)
            {
                var principal = _store.Binding.Descriptor.Sources.Single(source =>
                    source.Path == key.Key.PrincipalSourcePath);

                principalRoot = roots(principal);
                principalRow = Expression.Parameter(principalRoot.ElementType, "oldCanonicalPrincipal");
                principalRoot = GraphRelationalSourceQuery.Where(
                    principalRoot,
                    Expression.Lambda(
                        GraphRelationalEndpointMembership.Match(key.Key, principal, row, principalRow),
                        principalRow));

                var limited = Expression.Call(
                    typeof(Queryable),
                    nameof(Queryable.Take),
                    [principalRoot.ElementType],
                    principalRoot.Expression,
                    Expression.Constant(2));

                var count = Expression.Call(
                    typeof(Queryable),
                    nameof(Queryable.Count),
                    [principalRoot.ElementType],
                    limited);

                valid = Expression.AndAlso(valid, Expression.Equal(count, Expression.Constant(1)));
                canonical = principal.Key!;
            }

            for (var component = 0; component < key.Cells.Count; component++)
            {
                if (key.Cells[component] < 0)
                {
                    continue;
                }

                var value = principalRoot is null
                    ? GraphRelationalProjection.Component(canonical, component, row)
                    : GraphRelationalSourceQuery.First(
                        principalRoot,
                        Expression.Lambda(
                            GraphRelationalProjection.Component(canonical, component, principalRow!),
                            principalRow!));

                cells[key.Cells[component]] = Expression.Convert(value, typeof(object));
            }
        }

        Expression direction = Expression.Constant(-1L);

        if (Source.Kind is GraphSourceKind.Edge)
        {
            var kind = GraphRelationalOriginalIdentity.Kind(_store.Binding.Descriptor, Source, row);
            var present = Expression.NotEqual(kind, Expression.Constant(null, typeof(EdgeKind?)));
            valid = Expression.AndAlso(valid, present);
            direction = Expression.Condition(
                present,
                Expression.Convert(kind, typeof(long)),
                Expression.Constant(-1L));
        }

        cells[_kind] = Expression.Convert(direction, typeof(object));
        cells[_handled] = Expression.Convert(Expression.Constant(0L), typeof(object));
        cells[_valid] = Expression.Convert(
            Expression.Condition(
                valid,
                Expression.Constant(1L),
                Expression.Constant(0L)),
            typeof(object));

        return cells;
    }

    /// <summary>Excludes an old physical point already owned by an actual tracked before/after transition.</summary>
    internal Task MarkHandledAsync(
        GraphRelationalMutationRow point,
        CancellationToken cancellationToken
    ) => _stage.MarkPhysicalHandledAsync(_store.Binding.Descriptor, point, _locator, _handled, cancellationToken);

    /// <summary>Tests old physical membership using the original native key domain, including removed owners.</summary>
    internal ValueTask<bool> ContainsAsync(
        GraphRelationalMutationRow point,
        CancellationToken cancellationToken
    ) => _stage.ContainsPhysicalAsync(_store.Binding.Descriptor, point, _locator, cancellationToken);

    /// <summary>Restores bounded unhandled old rows without consulting any changed live principal.</summary>
    internal async IAsyncEnumerable<GraphRelationalMutationRow> ReadAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        await foreach (var captured in _stage
            .ReadAsync(cancellationToken)

            // WHY: ReadAsync already receives the same token;
            // keep the enumeration cancellation contract explicit.
            // ReSharper disable once RedundantWithCancellation
            .WithCancellation(cancellationToken)
            .ConfigureAwait(false))
        {
            if (Convert.ToInt64(captured.Values[_valid], CultureInfo.InvariantCulture) != 1)
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.EndpointIntegrityViolation,
                    "An old graph owner has no unique participating native principal or structural direction.");
            }

            if (Convert.ToInt64(captured.Values[_handled], CultureInfo.InvariantCulture) != 0)
            {
                continue;
            }

            var values = new Dictionary<IProperty, object?>(_properties.Count);

            for (var index = 0; index < _properties.Count; index++)
            {
                values.Add(_properties[index], captured.Values[index]);
            }

            GraphRelationalMutationRow? row = new(Source, values, _store.Execution);

            try
            {
                // WHY: Keep ordered index access to reconstruct captured key coordinates in their frozen key order.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var index = 0; index < _keys.Count; index++)
                {
                    var key = _keys[index];
                    var components = new object?[key.Cells.Count];

                    for (var component = 0; component < components.Length; component++)
                    {
                        components[component] = key.Cells[component] < 0
                            ? key.Key.Components[component].Literal!.Value
                            : captured.Values[key.Cells[component]];
                    }

                    row.CaptureKey(key.Key, GraphRelationalProjection.Compose(key.Key, components));
                }

                if (Source.Kind is GraphSourceKind.Edge)
                {
                    row.CaptureKind((EdgeKind)Convert.ToInt64(captured.Values[_kind], CultureInfo.InvariantCulture));
                }

                var published = row;
                row = null;

                yield return published;
            }
            finally
            {
                row?.Dispose();
            }
        }
    }

    private static int Position(
        IReadOnlyList<IProperty> properties,
        IProperty property
    )
    {
        for (var index = 0; index < properties.Count; index++)
        {
            if (ReferenceEquals(properties[index], property))
            {
                return index;
            }
        }

        throw Invalid("An old-source relation omitted an actual complete physical locator component.");
    }
}
