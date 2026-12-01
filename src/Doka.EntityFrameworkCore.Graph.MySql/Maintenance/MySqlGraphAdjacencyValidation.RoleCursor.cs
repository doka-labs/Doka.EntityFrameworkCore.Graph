namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphAdjacencyValidation
{
    // WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls):
    // a synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
    // allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
    /// <summary>Reads complete private-role scalar pages through their actual mapped primary order.</summary>
    internal sealed class RoleCursor : IDisposable
    {
        private readonly ulong _generation;
        private readonly IReadOnlyList<IProperty> _locator;

        private readonly MySqlGraphWriteProtection.MaintenanceScope _scope;

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        private object?[]? _after;
        private bool _disposed;
        private bool _ended;
        private bool _positionReserved;

        internal RoleCursor(
            MySqlGraphWriteProtection.MaintenanceScope scope,
            ulong generation,
            GraphAdjacencyTableRole role
        )
        {
            scope.Protection.GenerationState.RequireGeneration(generation);
            _scope = scope;
            _generation = generation;
            Table = scope.Protection.Table(role);
            _locator = Table.Metadata.FindPrimaryKey()
                    ?.Properties
                ?? throw Invalid("A derived role has no complete native page locator.");
        }

        internal MySqlGraphMutationTable Table { get; }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            Array.Clear(_after ?? []);
            _after = null;

            if (_positionReserved)
            {
                _positionReserved = false;
                _scope.Protection.Frame.Execution.Release(1);
            }
        }

        internal IQueryable CurrentQuery() => Query(includePosition: false);

        // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them
        // as object.
        internal async ValueTask<MySqlGraphRows<object?[]>?> ReadAsync(
            CancellationToken cancellationToken
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var protection = _scope.Protection;

            if (_ended)
            {
                return null;
            }

            if (!_positionReserved)
            {
                protection.Frame.Execution.Retain(1);
                _positionReserved = true;
            }

            var root = MySqlGraphSourceQuery.Ordered(Query(includePosition: true), _locator);
            var row = Expression.Parameter(root.ElementType, "role");
            var query = MySqlGraphSourceQuery.Select<object?[]>(
                root,
                Expression.Lambda(
                    MySqlGraphProjection.Locator(row, Table.Properties),
                    row));

            var page = await MySqlGraphRows<object?[]>
                .ReadAsync(
                    query,
                    protection.Frame.Execution,
                    PageSize(protection.Frame.Execution),
                    protection.Frame.Lease,
                    cancellationToken)
                .ConfigureAwait(false);

            if (page is null
                || page.Count == 0)
            {
                page?.Dispose();
                _ended = true;

                return null;
            }

            _after ??= new object?[_locator.Count];
            var last = page[^1];

            for (var index = 0; index < _after.Length; index++)
            {
                _after[index] = _locator[index]
                    .GetKeyValueComparer()
                    .Snapshot(last[Array.IndexOf(Table.Properties, _locator[index])]);
            }

            return page;
        }

        private IQueryable Query(
            bool includePosition
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var protection = _scope.Protection;
            List<MySqlGraphParameter> parameters = [];
            var scope = protection.ScopeValues(Table);
            scope.Add(Table.Property("Generation"), _generation);
            var sql = $$"""
                SELECT {{
                    string.Join(", ", Table.Properties.Select(property => Table.Column(property)))
                }} FROM {{Table.Address}} WHERE {{Table.Match(scope, parameters)}}
                """;

            if (includePosition && _after is not null)
            {
                var alternatives = new string[_locator.Count];

                for (var index = 0; index < alternatives.Length; index++)
                {
                    var parts = new List<string>(index + 1);

                    for (var prefix = 0; prefix <= index; prefix++)
                    {
                        var name = "seek" + parameters.Count.ToString(CultureInfo.InvariantCulture);
                        parameters.Add(
                            new MySqlGraphParameter(
                                name,
                                _locator[prefix]
                                    .GetRelationalTypeMapping(),
                                _after[prefix],
                                false));

                        parts.Add(
                            $$"""
                            {{Table.Column(_locator[prefix])}}{{
                                (prefix == index
                                    ? " > @"
                                    : " = @")
                            }}{{name}}
                            """);
                    }

                    alternatives[index] = $$"""({{string.Join(" AND ", parts)}})""";
                }

                sql += $$""" AND ({{string.Join(" OR ", alternatives)}})""";
            }

            sql += " LOCK IN SHARE MODE";
            var native = MySqlGraphSourceQuery.SqlRoot(
                protection.Frame.Lease.Context,
                Table.Metadata,
                sql,
                MySqlGraphSourceQuery.NativeParameters(protection.Frame.Lease, parameters));

            // WHY: Private-role inspection must see every stored row. These are Graph-owned
            // property-bag roles, not a Host population whose source predicates may be widened.
            return ((IQueryable<Dictionary<string, object>>)native).IgnoreQueryFilters();
        }
    }
}
