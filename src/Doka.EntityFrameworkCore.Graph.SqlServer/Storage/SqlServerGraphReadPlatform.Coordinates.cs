namespace Doka.EntityFrameworkCore.Graph.SqlServer;

internal sealed partial class SqlServerGraphReadPlatform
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
                    SELECT c.system_type_id, c.user_type_id, c.max_length, c.precision, c.scale,
                    c.collation_name, TYPE_ID(@type)
                    FROM sys.columns AS c
                    WHERE c.object_id = OBJECT_ID(@table, 'U')
                    AND c.name = @column
                    """;

                var command = Lease.CreateCommand(sql, cancellationToken);
                await using var commandDisposal = command.ConfigureAwait(false);
                AddParameter(command, "type", mapping.StoreTypeNameBase);
                AddParameter(command, "table", qualified);
                AddParameter(command, "column", address.Column);
                var reader = await command
                    .ExecuteReaderAsync(cancellationToken)
                    .ConfigureAwait(false);

                await using var readerDisposal = reader.ConfigureAwait(false);

                // WHY: The reader is not sequential, so ReadAsync has the row in memory and the synchronous getter does
                // not block; the async overload would only add a state machine per cell.
                // https://learn.microsoft.com/dotnet/api/system.data.common.dbdatareader.isdbnullasync
                if (!await reader
                        .ReadAsync(cancellationToken)
                        .ConfigureAwait(false)
                    || reader.IsDBNull(6))
                {
                    throw DomainConflict();
                }

                var systemType = Convert.ToInt32(reader.GetValue(0), CultureInfo.InvariantCulture);
                var type = reader.GetInt32(1);
                var expected = reader.GetInt32(6);

                if (type != expected
                    && !(type is 106 or 108 && expected is 106 or 108))
                {
                    throw DomainConflict();
                }

                RequireFacets(mapping, systemType, reader.GetInt16(2), reader.GetByte(3), reader.GetByte(4));
                var collation = reader.IsDBNull(5)
                    ? null
                    : reader.GetString(5);

                var observed = new GraphRelationalCoordinateFacts(
                    MappedValue(mapping, collation),
                    TypeIdentity(systemType, type),
                    collation?.ToUpperInvariant());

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

        protected override ValueTask ValidateDeclaredCoordinateAsync(
            GraphPropertyDescriptor declaration,
            GraphRelationalCoordinateFacts actual,
            CancellationToken cancellationToken
        )
        {
            Validate(Execution, cancellationToken);

            // WHY: Validate every declared native facet directly from its ordered mapped list.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < declaration.NativeFacts.Count; index++)
            {
                if (declaration.NativeFacts[index].Collation is { } expected
                    && (actual.Value.Collation is not { } observed || !SameAsciiIdentifier(expected, observed)))
                {
                    throw DomainConflict();
                }
            }

            return ValueTask.CompletedTask;
        }

        protected override async ValueTask<GraphRelationalCoordinateFacts> CaptureVirtualCoordinateAsync(
            GraphKeyComponentDescriptor component,
            CancellationToken cancellationToken
        )
        {
            var mapping = component.NativeMapping ?? throw DomainConflict();
            const string sql = """
                SELECT system_type_id, user_type_id, CONVERT(nvarchar(128), DATABASEPROPERTYEX(DB_NAME(),
                'Collation'))
                FROM sys.types
                WHERE user_type_id = TYPE_ID(@type)
                """;

            var command = Lease.CreateCommand(sql, cancellationToken);
            await using var commandDisposal = command.ConfigureAwait(false);
            AddParameter(command, "type", mapping.StoreTypeNameBase);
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

            var systemType = Convert.ToInt32(reader.GetValue(0), CultureInfo.InvariantCulture);
            var type = reader.GetInt32(1);
            var collation = systemType is 35 or 99 or 167 or 175 or 231 or 239
                ? reader.GetString(2)
                : null;

            var result = new GraphRelationalCoordinateFacts(
                MappedValue(mapping, collation),
                TypeIdentity(systemType, type),
                collation?.ToUpperInvariant());

            Validate(Execution, cancellationToken);

            return result;
        }

        private static void RequireFacets(
            RelationalTypeMapping mapping,
            int type,
            short length,
            byte precision,
            byte scale
        )
        {
            if (type is 165 or 167 or 173 or 175 or 231 or 239)
            {
                var expected = mapping.Size is { } size and > 0
                    ? checked(size
                        * (type is 231 or 239
                            ? 2
                            : 1))
                    : -1;

                if (length != expected)
                {
                    throw DomainConflict();
                }
            }

            if ((type is 106 or 108
                    && (precision != mapping.Precision || scale != (mapping.Scale ?? 0)))
                || (type is 41 or 42 or 43 && scale != (mapping.Precision ?? 7)))
            {
                throw DomainConflict();
            }
        }

        private static string TypeIdentity(
            int systemType,
            int userType
        ) => systemType is 106 or 108
            ? "sqlserver:decimal"
            : "sqlserver:" + userType.ToString(CultureInfo.InvariantCulture);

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
