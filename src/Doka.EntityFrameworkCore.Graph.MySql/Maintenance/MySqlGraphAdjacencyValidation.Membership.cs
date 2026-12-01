namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphAdjacencyValidation
{
    /// <summary>Composes reverse membership over the same current EF source roots and native role rows.</summary>
    private sealed class Membership : IDisposable
    {
        private readonly ulong? _generation;
        private readonly Dictionary<GraphAdjacencyTableRole, RoleCursor> _roles = [];
        private readonly MySqlGraphWriteProtection.MaintenanceScope _scope;
        private readonly Dictionary<GraphSourceDescriptor, MySqlGraphWriteProtection.CurrentSource> _sources = [];

        internal Membership(
            MySqlGraphWriteProtection.MaintenanceScope scope
        )
        {
            _scope = scope;
        }

        internal Membership(
            MySqlGraphWriteProtection.MaintenanceScope scope,
            ulong generation
        ) : this(scope)
        {
            _generation = generation;
        }

        public void Dispose()
        {
            Exception? failure = null;
            var boundary = _scope.Protection.Frame.Boundary;

            // WHY: Release _sources.Values entries in traversal order and merge each cleanup failure before
            // advancing.
            // ReSharper disable once ForeachCanBeConvertedToQueryUsingAnotherGetEnumerator
            foreach (var source in _sources.Values)
            {
                var cleanup = GraphReadCleanup.Capture(source, null);

                if (cleanup is not null)
                {
                    failure = MySqlGraphMutationCleanup.Append(boundary, failure, cleanup);
                }
            }

            // WHY: Release _roles.Values entries in traversal order and merge each cleanup failure before advancing.
            // ReSharper disable once ForeachCanBeConvertedToQueryUsingAnotherGetEnumerator
            foreach (var cursor in _roles.Values)
            {
                var cleanup = GraphReadCleanup.Capture(cursor, null);

                if (cleanup is not null)
                {
                    failure = MySqlGraphMutationCleanup.Append(boundary, failure, cleanup);
                }
            }

            _sources.Clear();
            _roles.Clear();
            GraphReadCleanup.Throw(failure);
        }

        internal (Expression Exists, Expression Claims) Endpoint(
            GraphKeyDescriptor endpoint,
            Expression row
        ) => MySqlGraphEndpointMembership.Bind(_scope.Protection.Descriptor.Sources, endpoint, row, Source);

        internal Expression DifferentNode(
            GraphSourceDescriptor source,
            Expression row
        ) => MySqlGraphEndpointMembership.DifferentClaim(_scope.Protection.Descriptor.Sources, source, row, Source);

        internal Expression DifferentOriginal(
            GraphSourceDescriptor source,
            Expression row
        ) => MySqlGraphOriginalIdentity.DifferentClaim(_scope.Protection.Descriptor, source, row, Source);

        internal Expression Present(
            GraphAdjacencyTableRole role,
            MySqlGraphMutationTable table,
            Func<IProperty, Expression> value
        )
        {
            var adjacency = _scope.Protection.Descriptor.Adjacency!;

            if (role is GraphAdjacencyTableRole.CompactNode)
            {
                return PresentNode(adjacency, table, value);
            }

            if (role is GraphAdjacencyTableRole.MultiArc)
            {
                return PresentMultiArc(table, value);
            }

            if (role is not GraphAdjacencyTableRole.CompactOriginal
                && adjacency.Tables.Any(candidate => candidate.Role is GraphAdjacencyTableRole.CompactOriginal))
            {
                return PresentMapped(table, value);
            }

            return PresentOriginal(adjacency, table, value);
        }

        private Expression PresentNode(
            GraphAdjacencyDescriptor adjacency,
            MySqlGraphMutationTable table,
            Func<IProperty, Expression> value
        )
        {
            Expression result = Expression.Constant(false);

            // WHY: Present folds adjacency.Endpoints operands into the native expression tree in their current
            // order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < adjacency.Endpoints.Count; index++)
            {
                var endpoint = adjacency.Endpoints[index];

                if (endpoint.Side is not GraphAdjacencyEndpointSide.Node)
                {
                    continue;
                }

                var source = _scope.Protection.Descriptor.Sources.Single(candidate =>
                    candidate.Path == endpoint.NodeSourcePath);

                var root = Source(source);
                var node = Expression.Parameter(root.ElementType, "node");
                var predicate = Witness(source, node, endpoint.PrincipalTuple, endpoint.WitnessTuple, value);

                for (var component = 0; component < source.Key!.Components.Count; component++)
                {
                    predicate = Expression.AndAlso(
                        predicate,
                        MySqlGraphProjection.Equal(
                            MySqlGraphProjection.Component(source.Key, component, node),
                            value(table.Property("N" + component.ToString(CultureInfo.InvariantCulture)))));
                }

                result = Expression.OrElse(
                    result,
                    MySqlGraphSourceQuery.Any(root, Expression.Lambda(predicate, node)));
            }

            return result;
        }

        private Expression PresentMultiArc(
            MySqlGraphMutationTable table,
            Func<IProperty, Expression> value
        )
        {
            var owner = Role(GraphAdjacencyTableRole.MultiOwner);
            var ownerRow = Expression.Parameter(owner.Query.ElementType, "owner");
            var predicate = MySqlGraphProjection.Equal(
                MySqlGraphProjection.Property(ownerRow, owner.Cursor.Table.Property("Kind")),
                value(table.Property("Kind")));

            var edge = _scope.Protection.Descriptor.Sources.First(source => source.Kind is GraphSourceKind.Edge);

            for (var component = 0; component < edge.Key!.Components.Count; component++)
            {
                var name = "L" + component.ToString(CultureInfo.InvariantCulture);
                predicate = Expression.AndAlso(
                    predicate,
                    MySqlGraphProjection.Equal(
                        MySqlGraphProjection.Property(ownerRow, owner.Cursor.Table.Property(name)),
                        value(table.Property(name))));
            }

            predicate = Expression.AndAlso(
                predicate,
                Present(
                    GraphAdjacencyTableRole.MultiOwner,
                    owner.Cursor.Table,
                    property => MySqlGraphProjection.Property(ownerRow, property)));

            return MySqlGraphSourceQuery.Any(owner.Query, Expression.Lambda(predicate, ownerRow));
        }

        private Expression PresentMapped(
            MySqlGraphMutationTable table,
            Func<IProperty, Expression> value
        )
        {
            var map = Role(GraphAdjacencyTableRole.CompactOriginal);
            var mapRow = Expression.Parameter(map.Query.ElementType, "originalMap");
            var predicate = MySqlGraphProjection.Equal(
                MySqlGraphProjection.Property(mapRow, map.Cursor.Table.Property("Original")),
                value(table.Property("Original")));

            predicate = Expression.AndAlso(
                predicate,
                Present(
                    GraphAdjacencyTableRole.CompactOriginal,
                    map.Cursor.Table,
                    property => MySqlGraphProjection.Property(mapRow, property)));

            return MySqlGraphSourceQuery.Any(map.Query, Expression.Lambda(predicate, mapRow));
        }

        private Expression PresentOriginal(
            GraphAdjacencyDescriptor adjacency,
            MySqlGraphMutationTable table,
            Func<IProperty, Expression> value
        )
        {
            Expression exists = Expression.Constant(false);

            // WHY: Present folds adjacency.Originals operands into the native expression tree in their current order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < adjacency.Originals.Count; index++)
            {
                var original = adjacency.Originals[index];

                // WHY: Present folds original.SourcePaths operands into the native expression tree in their current
                // order.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var path = 0; path < original.SourcePaths.Count; path++)
                {
                    var source = _scope.Protection.Descriptor.Sources.Single(candidate =>
                        candidate.Path == original.SourcePaths[path]);

                    var root = Source(source);
                    var row = Expression.Parameter(root.ElementType, "original");
                    var predicate = Witness(source, row, original.ScopedPrincipalTuple, original.WitnessTuple, value);

                    if (table.Metadata.FindProperty("Source") is { } selector)
                    {
                        predicate = Expression.AndAlso(
                            predicate,
                            MySqlGraphProjection.Equal(
                                value(selector),
                                Expression.Constant(original.Slot, selector.ClrType)));
                    }

                    if (_scope.Protection.Descriptor.IsMultigraph)
                    {
                        for (var component = 0; component < source.Key!.Components.Count; component++)
                        {
                            predicate = Expression.AndAlso(
                                predicate,
                                MySqlGraphProjection.Equal(
                                    MySqlGraphProjection.Component(source.Key, component, row),
                                    value(table.Property("L" + component.ToString(CultureInfo.InvariantCulture)))));
                        }
                    }

                    exists = Expression.OrElse(
                        exists,
                        MySqlGraphSourceQuery.Any(root, Expression.Lambda(predicate, row)));
                }
            }

            return exists;
        }

        private IQueryable Source(
            GraphSourceDescriptor source
        )
        {
            if (!_sources.TryGetValue(source, out var current))
            {
                current = _scope.OpenSource(source);
                _sources.Add(source, current);
            }

            return current.CurrentQuery();
        }

        private (RoleCursor Cursor, IQueryable Query) Role(
            GraphAdjacencyTableRole role
        )
        {
            if (!_roles.TryGetValue(role, out var cursor))
            {
                cursor = new RoleCursor(
                    _scope,
                    _generation
                    ?? throw Invalid("Stored membership requires its actual protected generation."),
                    role);

                _roles.Add(role, cursor);
            }

            return (cursor, cursor.CurrentQuery());
        }

        private static Expression Witness(
            GraphSourceDescriptor source,
            ParameterExpression row,
            IReadOnlyList<GraphPropertyDescriptor> principal,
            IReadOnlyList<GraphPropertyDescriptor> witness,
            Func<IProperty, Expression> value
        )
        {
            Expression result = Expression.Constant(true);

            for (var index = 0; index < principal.Count; index++)
            {
                // Actual compiler aliases retain their complete physical tuple. Never infer a
                // property from a CLR key name or treat an omitted sparse witness as a match.
                var property = principal[index].Metadata;

                if (!source
                    .Metadata
                    .GetProperties()
                    .Contains(property))
                {
                    var store = StoreObjectIdentifier.Table(
                        source.Metadata.GetTableName()!,
                        source.Metadata.GetSchema());

                    var column = property.GetColumnName(store);
                    property = source
                        .Metadata
                        .GetProperties()
                        .Single(candidate => candidate.GetColumnName(store) == column);
                }

                result = Expression.AndAlso(
                    result,
                    MySqlGraphProjection.Equal(
                        MySqlGraphProjection.Property(row, property),
                        value(witness[index].Metadata)));
            }

            return result;
        }
    }
}
