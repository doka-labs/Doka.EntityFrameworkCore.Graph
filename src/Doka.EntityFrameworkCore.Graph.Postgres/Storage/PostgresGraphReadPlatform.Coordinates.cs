namespace Doka.EntityFrameworkCore.Graph.Postgres;

internal sealed partial class PostgresGraphReadPlatform
{
    private sealed partial class Session
    {
        protected override async ValueTask<GraphRelationalCoordinateFacts> CaptureNativeCoordinateAsync(
            IProperty property,
            CancellationToken cancellationToken
        )
        {
            var mapping = property.GetRelationalTypeMapping();
            var addresses = ColumnAddresses(property);
            GraphRelationalCoordinateFacts? result = null;

            // WHY: Compare native facts at each stored column address in its existing index order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < addresses.Count; index++)
            {
                var address = addresses[index];
                var qualified = Quote(address.Table);

                if (address.Schema is not null)
                {
                    qualified = $$"""{{Quote(address.Schema)}}.{{qualified}}""";
                }

                const string sql = """
                    SELECT a.atttypid::bigint, a.atttypmod, a.attcollation::bigint, c.collname::text,
                    n.nspname::text, COALESCE(a.atttypid = pg_catalog.to_regtype(@type)::oid, FALSE)
                    FROM pg_catalog.pg_attribute AS a
                    LEFT
                    JOIN pg_catalog.pg_collation AS c
                    ON c.oid = a.attcollation
                    LEFT
                    JOIN pg_catalog.pg_namespace AS n
                    ON n.oid = c.collnamespace
                    WHERE a.attrelid = pg_catalog.to_regclass(@table)
                    AND a.attname = @column
                    AND a.attnum > 0
                    AND NOT a.attisdropped
                    """;

                var command = Lease.CreateCommand(sql, cancellationToken);
                await using var commandDisposal = command.ConfigureAwait(false);
                AddParameter(command, "type", mapping.StoreType);
                AddParameter(command, "table", qualified);
                AddParameter(command, "column", address.Column);
                var reader = await command
                    .ExecuteReaderAsync(cancellationToken)
                    .ConfigureAwait(false);

                await using var readerDisposal = reader.ConfigureAwait(false);

                if (!await reader
                        .ReadAsync(cancellationToken)
                        .ConfigureAwait(false)
                    || !reader.GetBoolean(5))
                {
                    throw DomainConflict();
                }

                var type = reader.GetInt64(0);
                var modifier = reader.GetInt32(1);

                // WHY: The reader is not sequential, so ReadAsync has the row in memory and the synchronous getter does
                // not block; the async overload would only add a state machine per cell.
                // https://learn.microsoft.com/dotnet/api/system.data.common.dbdatareader.isdbnullasync
                var collation = reader.GetInt64(2);
                RequireModifier(mapping, modifier);
                var name = reader.IsDBNull(3)
                    ? null
                    : reader.GetString(3);

                var schema = reader.IsDBNull(4)
                    ? null
                    : reader.GetString(4);

                var observed = new GraphRelationalCoordinateFacts(
                    MappedValue(mapping, name, schema),
                    TypeIdentity(type),
                    collation == 0
                        ? null
                        : collation.ToString(CultureInfo.InvariantCulture));

                if ((result is not null
                        && (result.EqualityFamily != observed.EqualityFamily
                            || result.CollationIdentity != observed.CollationIdentity))
                    || await reader
                        .ReadAsync(cancellationToken)
                        .ConfigureAwait(false))
                {
                    throw DomainConflict();
                }

                result ??= observed;
                Validate(Execution, cancellationToken);
            }

            return result ?? throw DomainConflict();
        }

        protected override async ValueTask ValidateDeclaredCoordinateAsync(
            GraphPropertyDescriptor declaration,
            GraphRelationalCoordinateFacts actual,
            CancellationToken cancellationToken
        )
        {
            // WHY: Validate every declared native facet directly from its ordered mapped list.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < declaration.NativeFacts.Count; index++)
            {
                if (declaration.NativeFacts[index].Collation is not { } expected)
                {
                    continue;
                }

                var command = Lease.CreateCommand(
                    "SELECT pg_catalog.to_regcollation(@collation)::oid::bigint",
                    cancellationToken);

                await using var commandDisposal = command.ConfigureAwait(false);

                // WHY: Npgsql treats the configured collation as one case-sensitive identifier.
                // regcollation parses SQL names, so an unquoted C would resolve as lowercase c.
                AddParameter(command, "collation", Quote(expected));
                var resolved = await command
                    .ExecuteScalarAsync(cancellationToken)
                    .ConfigureAwait(false);

                if (resolved is null or DBNull
                    || actual.CollationIdentity is null
                    || Convert
                        .ToInt64(resolved, CultureInfo.InvariantCulture)
                        .ToString(CultureInfo.InvariantCulture)
                    != actual.CollationIdentity)
                {
                    throw DomainConflict();
                }

                Validate(Execution, cancellationToken);
            }
        }

        protected override async ValueTask<GraphRelationalCoordinateFacts> CaptureVirtualCoordinateAsync(
            GraphKeyComponentDescriptor component,
            CancellationToken cancellationToken
        )
        {
            var mapping = component.NativeMapping ?? throw DomainConflict();
            const string sql = """
                SELECT t.oid::bigint, t.typcollation::bigint, c.collname::text, n.nspname::text
                FROM pg_catalog.pg_type AS t
                LEFT
                JOIN pg_catalog.pg_collation AS c
                ON c.oid = t.typcollation
                LEFT
                JOIN pg_catalog.pg_namespace AS n
                ON n.oid = c.collnamespace
                WHERE t.oid = pg_catalog.to_regtype(@type)
                """;

            var command = Lease.CreateCommand(sql, cancellationToken);
            await using var commandDisposal = command.ConfigureAwait(false);
            AddParameter(command, "type", mapping.StoreType);
            var reader = await command
                .ExecuteReaderAsync(cancellationToken)
                .ConfigureAwait(false);

            await using var readerDisposal = reader.ConfigureAwait(false);

            if (!await reader
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                throw DomainConflict();
            }

            // WHY: The reader is not sequential, so ReadAsync has the row in memory and the synchronous getter does not
            // block; the async overload would only add a state machine per cell.
            // https://learn.microsoft.com/dotnet/api/system.data.common.dbdatareader.isdbnullasync
            var type = reader.GetInt64(0);
            var collation = reader.GetInt64(1);
            var result = new GraphRelationalCoordinateFacts(
                MappedValue(
                    mapping,
                    reader.IsDBNull(2)
                        ? null
                        : reader.GetString(2),
                    reader.IsDBNull(3)
                        ? null
                        : reader.GetString(3)),
                TypeIdentity(type),
                collation == 0
                    ? null
                    : collation.ToString(CultureInfo.InvariantCulture));

            Validate(Execution, cancellationToken);

            return result;
        }

        private static void RequireModifier(
            RelationalTypeMapping mapping,
            int actual
        )
        {
            var storeBase = mapping.StoreTypeNameBase.ToLowerInvariant();
            var expected = storeBase switch
            {
                "character varying" or "varchar" or "character" or "char" or "bpchar" =>
                    mapping.Size is { } size
                        ? checked(size + 4)
                        : -1,
                "numeric" or "decimal" => mapping.Precision is { } precision
                    ? checked(((precision << 16) | ((mapping.Scale ?? 0) & 0x7ff)) + 4)
                    : -1,
                "timestamp"
                    or "timestamp without time zone"
                    or "timestamp with time zone"
                    or "timestamptz"
                    or "time"
                    or "time without time zone"
                    or "time with time zone"
                    or "timetz" =>
                    mapping.Precision ?? -1,
                _ => actual,
            };

            // WHY: A wider native varchar or different numeric scale can invalidate the compiled
            // carrier's parameter codec even when the primitive type OID is unchanged.
            if (actual != expected)
            {
                throw DomainConflict();
            }
        }

        private static string TypeIdentity(
            long oid
        ) => oid is 25 or 1043
            ? "pg:text"
            : "pg:" + oid.ToString(CultureInfo.InvariantCulture);

        private static void AddParameter(
            DbCommand command,
            string name,
            string value
        )
        {
            var parameter = command.CreateParameter();
            parameter.ParameterName = name;
            parameter.Value = value;
            command.Parameters.Add(parameter);
        }
    }
}
