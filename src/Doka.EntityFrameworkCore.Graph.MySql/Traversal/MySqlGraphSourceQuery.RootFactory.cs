namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphSourceQuery
{
    private sealed class RootFactory
    {
        private readonly IEntityType _metadata;

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        private Func<DbContext, string, object[], IQueryable>? _createSql;

        // WHY: This is an identity token whose owner type differs per caller; it is only compared by reference.
        private object? _sqlGate;

        internal RootFactory(
            IEntityType metadata
        )
        {
            _metadata = metadata;
            var context = Expression.Parameter(typeof(DbContext), "context");
            var set = Set(context);
            var root = Expression.Call(
                typeof(EntityFrameworkQueryableExtensions),
                nameof(EntityFrameworkQueryableExtensions.AsNoTracking),
                [metadata.ClrType],
                set);

            Create = Expression
                .Lambda<Func<DbContext, IQueryable>>(root, context)
                .Compile();
        }

        internal Func<DbContext, IQueryable> Create { get; }

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        internal IQueryable CreateSql(
            DbContext context,
            string sql,
            object[] parameters
        )
        {
            var factory = Volatile.Read(ref _createSql);

            if (factory is null)
            {
                // WHY: Ordinary graph reads neither compile nor allocate the optional writer delegate or gate.
                var gate = LazyInitializer.EnsureInitialized(ref _sqlGate, static () => new object());

                lock (gate)
                {
                    factory = _createSql;

                    if (factory is null)
                    {
                        factory = CompileSql();
                        Volatile.Write(ref _createSql, factory);
                    }
                }
            }

            return factory(context, sql, parameters);
        }

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        private Func<DbContext, string, object[], IQueryable> CompileSql()
        {
            var context = Expression.Parameter(typeof(DbContext), "context");
            var sql = Expression.Parameter(typeof(string), "sql");
            var parameters = Expression.Parameter(typeof(object[]), "parameters");
            Expression native = Expression.Call(
                typeof(RelationalQueryableExtensions),
                nameof(RelationalQueryableExtensions.FromSqlRaw),
                [_metadata.ClrType],
                Set(context),
                sql,
                parameters);

            native = Expression.Call(
                typeof(EntityFrameworkQueryableExtensions),
                nameof(EntityFrameworkQueryableExtensions.AsNoTracking),
                [_metadata.ClrType],
                native);

            native = Expression.Call(
                typeof(EntityFrameworkQueryableExtensions),
                nameof(EntityFrameworkQueryableExtensions.IgnoreAutoIncludes),
                [_metadata.ClrType],
                native);

            // WHY: Keep the actual DbSet expression until FromSqlRaw has been built. A composed
            // no-tracking IQueryable is not a DbSet and cannot be cast back into a valid native root.

            return Expression
                .Lambda<Func<DbContext, string, object[], IQueryable>>(
                    native,
                    context,
                    sql,
                    parameters)
                .Compile();
        }

        private MethodCallExpression Set(
            ParameterExpression context
        )
        {
            var method = typeof(DbContext)
                .GetMethods()
                .Single(candidate => candidate is { Name: nameof(DbContext.Set), IsGenericMethodDefinition: true }
                    && candidate.GetParameters()
                        .Length
                    == (_metadata.HasSharedClrType
                        ? 1
                        : 0))
                .MakeGenericMethod(_metadata.ClrType);

            return _metadata.HasSharedClrType
                ? Expression.Call(context, method, Expression.Constant(_metadata.Name))
                : Expression.Call(context, method);
        }
    }
}
