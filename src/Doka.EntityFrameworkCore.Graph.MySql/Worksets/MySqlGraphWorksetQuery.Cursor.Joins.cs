namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphWorksetQuery
{
    private sealed partial class Cursor<TGraphKey, TNodeKey, TEdgeKey>
    {
        // WHY: EF Core supports only Dictionary<string, object> as a property-bag entity type, so these rows keep
        // that type.
        // https://learn.microsoft.com/ef/core/modeling/shadow-properties#property-bag-entity-types
        private IQueryable Join(
            GraphSourceDescriptor edge,
            MySqlGraphAdjacencyRead? adjacency
        )
        {
            var currentRoot = CurrentRoot(_session, _workset, _portion);
            var current = Expression.Parameter(typeof(Dictionary<string, object>), "current");
            var original = Expression.Parameter(edge.Metadata.ClrType, "original");
            var sourceRoot = _source.Identity.Root(edge);
            var joinedType = typeof(MySqlGraphWorksetJoin<>).MakeGenericType(edge.Metadata.ClrType);
            var result = Expression.New(
                joinedType
                    .GetConstructors()
                    .Single(),
                [current, original],
                joinedType.GetProperty("Current")!,
                joinedType.GetProperty("Original")!);

            var collection = Expression.Lambda(
                typeof(Func<,>).MakeGenericType(
                    current.Type,
                    typeof(IEnumerable<>).MakeGenericType(original.Type)),
                sourceRoot.Expression,
                current);

            var expression = Expression.Call(
                typeof(Queryable),
                nameof(Queryable.SelectMany),
                [current.Type, original.Type, joinedType],
                currentRoot.Expression,
                Expression.Quote(collection),
                Expression.Quote(Expression.Lambda(result, current, original)));

            var joined = currentRoot.Provider.CreateQuery(expression);
            var row = Expression.Parameter(joinedType, "joined");
            var anchor = Expression.Property(row, "Current");
            var host = Expression.Property(row, "Original");
            var kind = Kind(edge, host);
            var forward = Matches(edge.SourceKey!, host, anchor);
            var reverse = Matches(edge.TargetKey!, host, anchor);
            var incident = MySqlGraphIncidence.Match(kind, forward, reverse, _direction);

            if (adjacency is not null)
            {
                var components = new Expression[_workset.Key.Components.Count];

                for (var index = 0; index < components.Length; index++)
                {
                    components[index] = MySqlGraphProjection.Property(
                        anchor,
                        _rowMetadata.FindProperty("K" + index.ToString(CultureInfo.InvariantCulture))!);
                }

                incident = Expression.AndAlso(
                    incident,
                    adjacency.IncidentOriginal(edge, host, components, _direction));
            }

            joined = MySqlGraphSourceQuery.Where(joined, Expression.Lambda(incident, row));

            if (_address is not null)
            {
                joined = _address.Frontier(joined, _workset, _portion, _rowMetadata);
            }

            joined = Order(
                joined,
                row,
                MySqlGraphProjection.Property(anchor, _rowMetadata.FindProperty("Sequence")!),
                false);

            var locator = MySqlGraphSourceQuery.Locator(edge);

            // WHY: Append physical locator ordering columns in declared key order to stabilize the observed-row
            // join output.
            // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
            for (var index = 0; index < locator.Count; index++)
            {
                joined = Order(joined, row, MySqlGraphProjection.Property(host, locator[index]), true);
            }

            return joined;
        }

        private Expression Matches(
            GraphKeyDescriptor endpoint,
            Expression edge,
            Expression current
        )
        {
            if (endpoint.BindingKind is GraphEndpointBindingKind.Direct)
            {
                return EqualKeys(endpoint, edge, current);
            }

            Expression present = Expression.Constant(false);

            // WHY: Matches folds _source.Identity.Nodes operands into the native expression tree in their current
            // order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < _source.Identity.Nodes.Count; index++)
            {
                var source = _source.Identity.Nodes[index];

                if (endpoint.PrincipalSourcePath is { } selected
                    && selected != source.Path)
                {
                    continue;
                }

                var principal = Expression.Parameter(source.Metadata.ClrType, "principal");
                var match = EqualKeys(source.Key!, principal, current);

                for (var component = 0; component < endpoint.DependentForeignKey.Count; component++)
                {
                    match = Expression.AndAlso(
                        match,
                        MySqlGraphProjection.Equal(
                            MySqlGraphProjection.Property(edge, endpoint.DependentForeignKey[component]),
                            MySqlGraphProjection.Property(principal, endpoint.PrincipalKey[component])));
                }

                present = Expression.OrElse(
                    present,
                    MySqlGraphSourceQuery.Any(
                        _source.Identity.Root(source),
                        Expression.Lambda(match, principal)));
            }

            return present;
        }

        private Expression EqualKeys(
            GraphKeyDescriptor key,
            Expression source,
            Expression current
        )
        {
            Expression match = Expression.Constant(true);

            for (var index = 0; index < key.Components.Count; index++)
            {
                match = Expression.AndAlso(
                    match,
                    MySqlGraphProjection.Equal(
                        MySqlGraphProjection.Component(key.Components[index], source),
                        MySqlGraphProjection.Property(
                            current,
                            _rowMetadata.FindProperty("K" + index.ToString(CultureInfo.InvariantCulture))!)));
            }

            return match;
        }

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        private NewExpression Projection(
            GraphSourceDescriptor source,
            Expression edge,
            Expression current
        )
        {
            var from = _source.Identity.Endpoint(source.SourceKey!, edge);
            var to = _source.Identity.Endpoint(source.TargetKey!, edge);
            var kind = Kind(source, edge);
            var key = _request.Binding.Descriptor.IsMultigraph
                ? MySqlGraphProjection.ReadKey(source.Key!, edge)
                : Expression.New(
                    typeof(SimpleEdgeKey<TNodeKey>)
                        .GetConstructors()
                        .Single(),
                    from.Key,
                    to.Key,
                    kind);

            var admission = _source.Identity.EdgeAdmission(source, edge, from.Key, to.Key, key, kind);
            var native = MySqlGraphEdgeRowProjection<TGraphKey, TNodeKey, TEdgeKey>.Build(
                _request.Binding.Descriptor.IsMultigraph,
                from,
                to,
                key,
                kind,
                admission,
                _source.Identity.EndpointAdmissionMask(source, edge));

            var anchor = Expression.NewArrayInit(
                typeof(object),
                _workset.Key.Components.Select((_, index) =>
                    Expression.Convert(
                        MySqlGraphProjection.Property(
                            current,
                            _rowMetadata.FindProperty("K" + index.ToString(CultureInfo.InvariantCulture))!),
                        typeof(object))));

            return Expression.New(
                typeof(MySqlGraphWorksetEdgeRow<TNodeKey>)
                    .GetConstructors()
                    .Single(),
                anchor,
                native);
        }

        private Expression Kind(
            GraphSourceDescriptor source,
            Expression row
        ) => MySqlGraphProjection.EdgeKind(source, row, _request.Binding.Descriptor.Kind);

        private static IQueryable Order(
            IQueryable source,
            ParameterExpression row,
            Expression value,
            bool then
        ) => source.Provider.CreateQuery(
            Expression.Call(
                typeof(Queryable),
                then
                    ? nameof(Queryable.ThenBy)
                    : nameof(Queryable.OrderBy),
                [row.Type, value.Type],
                source.Expression,
                Expression.Quote(Expression.Lambda(value, row))));

        private int Capacity()
        {
            var capacity = MaximumBatchSize;

            if (_session.Execution.RemainingTransitions is { } transitions)
            {
                capacity = (int)Math.Min(capacity, transitions);
            }

            if (_session.Execution.RemainingRetainedRecords is { } records)
            {
                capacity = (int)Math.Min(
                    capacity,
                    Math.Max(
                        0,
                        (records
                            - (_address is null
                                ? 3
                                : 4))
                        / 3));
            }

            return capacity;
        }
    }
}
