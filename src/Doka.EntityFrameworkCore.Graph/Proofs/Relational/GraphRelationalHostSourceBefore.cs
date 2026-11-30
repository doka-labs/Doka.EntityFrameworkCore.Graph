namespace Doka.EntityFrameworkCore.Graph;

// WHY: Release awaits owned asynchronous resources, such as readers, enumerators, sessions or cleanup commands, and
// keeps original and cleanup failures in order; a synchronous Dispose would have to block on that work, so the type
// offers only DisposeAsync.
/// <summary>Streams old source membership and canonical keys through the existing native input owner.</summary>
internal sealed class GraphRelationalHostSourceBefore : IAsyncDisposable
{
    private readonly int _handled;
    private readonly IReadOnlyList<KeyCells> _keys;
    private readonly int _kind;
    private readonly IReadOnlyList<(int ColumnOrdinal, IProperty Property)> _locator;
    private readonly IReadOnlyList<IProperty> _properties;
    private readonly GraphRelationalMutationInputStage _stage;
    private readonly GraphRelationalMutationStore _store;
    private readonly int _valid;
    private bool _disposed;

    private GraphRelationalHostSourceBefore(
        GraphRelationalMutationStore store,
        GraphSourceDescriptor source,
        GraphRelationalMutationInputStage stage,
        IReadOnlyList<IProperty> properties,
        IReadOnlyList<KeyCells> keys,
        IReadOnlyList<(int ColumnOrdinal, IProperty Property)> locator,
        int kind,
        int handled,
        int valid
    )
    {
        _store = store;
        Source = source;
        _stage = stage;
        _properties = properties;
        _keys = keys;
        _locator = locator;
        _kind = kind;
        _handled = handled;
        _valid = valid;
    }

    /// <summary>Gets the actual logical source whose old participating physical population was captured.</summary>
    internal GraphSourceDescriptor Source { get; }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        await _stage
            .DisposeAsync()
            .ConfigureAwait(false);
    }

    /// <summary>Captures the old population in bounded pages before Host persistence changes its joins.</summary>
    internal static async ValueTask<GraphRelationalHostSourceBefore> CaptureAsync(
        GraphRelationalMutationStore store,
        GraphSourceDescriptor source,
        CancellationToken cancellationToken
    )
    {
        var properties = GraphRelationalMutationSelection.Snapshot(store.Binding.Descriptor, source.Metadata);
        List<GraphRelationalMutationInputColumn> fields = [];

        // WHY: Keep each value column name aligned with the physical property index used by the capture projection.
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < properties.Count; index++)
        {
            var property = properties[index];
            fields.Add(
                new GraphRelationalMutationInputColumn(
                    "value" + index.ToString(CultureInfo.InvariantCulture),
                    property.GetRelationalTypeMapping(),
                    source,
                    property));
        }

        List<KeyCells> keys = [];

        for (var index = 0; index < 4; index++)
        {
            var key = index switch
            {
                0 => source.GraphKey,
                1 => source.Key,
                2 => source.SourceKey,
                _ => source.TargetKey,
            };

            if (key is null
                || keys.Any(item => ReferenceEquals(item.Key, key)))
            {
                continue;
            }

            var cells = new int[key.Components.Count];

            for (var component = 0; component < cells.Length; component++)
            {
                var part = key.Components[component];
                cells[component] = -1;

                if (part.Literal is not null)
                {
                    continue;
                }

                cells[component] = fields.Count;
                fields.Add(
                    new GraphRelationalMutationInputColumn(
                        "key"
                        + fields.Count
                            .ToString(CultureInfo.InvariantCulture),
                        part.NativeMapping
                        ?? throw Invalid("A captured canonical coordinate lost its declared native mapping."),
                        null,
                        part.Property?.Metadata));
            }

            keys.Add(new KeyCells(key, cells));
        }

        var integer = store
                .Binding
                .Context
                .GetService<IRelationalTypeMappingSource>()
                .FindMapping(typeof(long))
            ?? throw Invalid("An old-source relation requires an exact native Int64 transport.");

        var kind = fields.Count;
        fields.Add(new GraphRelationalMutationInputColumn("kind", integer, null, null));
        var handled = fields.Count;
        fields.Add(new GraphRelationalMutationInputColumn("handled", integer, null, null));
        var valid = fields.Count;
        fields.Add(new GraphRelationalMutationInputColumn("valid", integer, null, null));
        var locator = GraphRelationalSourceQuery
            .Locator(source)
            .Select(property =>
                (ColumnOrdinal: Position(properties, property), Property: property))
            .ToArray();

        var stage = await store
            .CreateInputStageAsync(fields, cancellationToken)
            .ConfigureAwait(false);

        var result = new GraphRelationalHostSourceBefore(
            store,
            source,
            stage,
            properties,
            keys,
            locator,
            kind,
            handled,
            valid);

        try
        {
            await result
                .CaptureRowsAsync(fields.Count, cancellationToken)
                .ConfigureAwait(false);

            return result;
        }
        catch (Exception primary)
        {
            try
            {
                await result
                    .DisposeAsync()
                    .ConfigureAwait(false);
            }
            catch (Exception cleanup)
            {
                store.Boundary.RecordCleanup(cleanup);
            }

            GraphReadCleanup.Throw(primary);

            throw;
        }
    }

    private async ValueTask CaptureRowsAsync(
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
    internal ValueTask MarkHandledAsync(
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

    private static GraphMutationRejectedException Invalid(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);

    private sealed record KeyCells(
        GraphKeyDescriptor Key,
        IReadOnlyList<int> Cells
    );
}
