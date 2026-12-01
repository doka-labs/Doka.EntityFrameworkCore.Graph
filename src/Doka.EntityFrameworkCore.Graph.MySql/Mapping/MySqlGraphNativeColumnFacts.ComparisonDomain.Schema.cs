namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphNativeColumnFacts
{
    internal sealed partial class ComparisonDomain
    {
        private static void RequireColumnsHeader(
            MySqlDataReader data
        ) => RequireHeader(
            data,
            [
                "Field", "Type", "Collation", "Null", "Key", "Default", "Extra",
                "Privileges", "Comment",
            ]);

        private static void RequireIndexHeader(
            MySqlDataReader data
        ) => RequireHeader(
            data,
            [
                "Table", "Non_unique", "Key_name", "Seq_in_index", "Column_name", "Collation",
                "Cardinality", "Sub_part", "Packed", "Null", "Index_type", "Comment", "Index_comment",
                "Ignored",
            ]);

        private static void RequireCreateHeader(
            MySqlDataReader data
        )
        {
            if (data.FieldCount != 2
                || data.GetName(0) != "Table"
                || data.GetName(1) != "Create Table")
            {
                throw Unsupported("The actual comparison CREATE projection has an unexpected shape.");
            }
        }

        private void RequireField(
            MySqlDataReader data,
            int count,
            Column child
        )
        {
            var sequence = count == 0;
            var expectedType = sequence
                ? data.GetString(1) is "bigint" or "bigint(20)"
                : _profile switch
                {
                    Profile.Text => data.GetString(1) == "longtext",
                    Profile.Binary => data.GetString(1) == "longblob",
                    Profile.Decimal => data.GetString(1) == "decimal(65,30)",
                    _ => false,
                };

            // WHY: The reader is not sequential, so ReadAsync has the row in memory and the synchronous
            // getter does not block; the async overload would only add a state machine per cell.
            // https://learn.microsoft.com/dotnet/api/system.data.common.dbdatareader.isdbnullasync
            if (count > 1
                || data.GetString(0)
                != (sequence
                    ? "Sequence"
                    : "Input")
                || !expectedType
                || data.GetString(3)
                != (sequence
                    ? "NO"
                    : "YES")
                || !data.IsDBNull(5)
                || data.IsDBNull(6)
                || data.GetString(6) != ""
                || (!sequence && _profile is Profile.Text
                    ? data.IsDBNull(2)
                    || !StringComparer.OrdinalIgnoreCase.Equals(data.GetString(2), child.Collation)
                    : !data.IsDBNull(2)))
            {
                throw Unsupported(
                    "The actual comparison dictionary differs from its qualified field image.");
            }
        }

        private int IndexBit(
            MySqlDataReader data,
            int seen,
            MySqlGraphTemporaryWorkspace.Table table
        )
        {
            var primary = data.GetString(2) == "PRIMARY";
            var bit = primary
                ? 1
                : 2;

            var nativeType = data.GetString(10);
            var helper = _binding.Context.GetService<ISqlGenerationHelper>();

            // WHY: The reader is not sequential, so ReadAsync has the row in memory and the synchronous
            // getter does not block; the async overload would only add a state machine per cell.
            // https://learn.microsoft.com/dotnet/api/system.data.common.dbdatareader.isdbnullasync
            if ((!primary && data.GetString(2) != "InputIdentity")
                || (seen & bit) != 0
                || helper.DelimitIdentifier(data.GetString(0)) != table.Address
                || data.GetInt32(1) != 0
                || data.GetInt32(3) != 1
                || data.IsDBNull(4)
                || data.GetString(4)
                != (primary
                    ? "Sequence"
                    : "Input")
                || data.IsDBNull(5)
                || data.GetString(5) != "A"
                || !data.IsDBNull(7)
                || data.GetString(13) != "NO"
                || (primary || _profile is Profile.Decimal
                    ? nativeType != "BTREE"
                    : nativeType is not ("HASH" or "BTREE")))
            {
                throw Unsupported(
                    "The dictionary lost its complete unique native input or sequence index.");
            }

            return bit;
        }

        private async Task RequireNativeSchemaAsync(
            MySqlGraphNativeMetadataReader owner,
            Column child,
            CancellationToken cancellationToken
        )
        {
            var table = Table ?? throw Invariant("A native dictionary requires its actual created table.");
            await ReadSchemaAsync(
                    owner,
                    $$"""SHOW FULL COLUMNS FROM {{table.Address}}""",
                    RequireColumnsHeader,
                    async (data, operationCancellationToken) =>
                    {
                        var count = 0;
                        while (await data
                            .ReadAsync(operationCancellationToken)
                            .ConfigureAwait(false))
                        {
                            owner.Validate(operationCancellationToken);
                            RequireField(data, count, child);
                            count++;
                        }

                        if (count != 2)
                        {
                            throw Unsupported("The comparison dictionary is missing an exact native field.");
                        }
                    },
                    operationCancellationToken: cancellationToken)
                .ConfigureAwait(false);

            await ReadSchemaAsync(
                    owner,
                    $$"""SHOW INDEX FROM {{table.Address}}""",
                    RequireIndexHeader,
                    async (data, operationCancellationToken) =>
                    {
                        var seen = 0;
                        while (await data
                            .ReadAsync(operationCancellationToken)
                            .ConfigureAwait(false))
                        {
                            owner.Validate(operationCancellationToken);
                            var bit = IndexBit(data, seen, table);
                            seen |= bit;
                        }

                        if (seen != 3)
                        {
                            throw Unsupported("The dictionary is missing its complete native unique input index.");
                        }
                    },
                    operationCancellationToken: cancellationToken)
                .ConfigureAwait(false);

            await ReadSchemaAsync(
                    owner,
                    $$"""SHOW CREATE TABLE {{table.Address}}""",
                    RequireCreateHeader,
                    async (data, operationCancellationToken) =>
                    {
                        if (!await data
                                .ReadAsync(operationCancellationToken)
                                .ConfigureAwait(false)
                            || _binding
                                .Context
                                .GetService<ISqlGenerationHelper>()
                                .DelimitIdentifier(data.GetString(0))
                            != table.Address
                            || !data
                                .GetString(1)
                                .Contains("ENGINE=InnoDB", StringComparison.OrdinalIgnoreCase)
                            || (_profile is not Profile.Decimal
                                && !data
                                    .GetString(1)
                                    .Contains("USING HASH", StringComparison.OrdinalIgnoreCase))
                            || await data
                                .ReadAsync(operationCancellationToken)
                                .ConfigureAwait(false))
                        {
                            throw Unsupported(
                                "The native dictionary lacks its original full-value hash uniqueness recipe.");
                        }
                    },
                    operationCancellationToken: cancellationToken)
                .ConfigureAwait(false);
        }

        private async Task ReadSchemaAsync(
            MySqlGraphNativeMetadataReader owner,
            string sql,
            Action<MySqlDataReader> header,
            Func<MySqlDataReader, CancellationToken, ValueTask> consume,
            CancellationToken operationCancellationToken
        )
        {
            RelationalDataReader? reader = null;
            Exception? primary = null;
            try
            {
                RequireCurrent(_frame, _binding, _source, _role);
                var dispatched = await owner
                    .ReadAsync(sql, [], operationCancellationToken)
                    .ConfigureAwait(false);

                reader = dispatched.Reader;
                var data = MySqlGraphNativeMetadataReader.RequireNativeProjection(dispatched.NativeReader);
                header(data);
                await consume(data, operationCancellationToken)
                    .ConfigureAwait(false);

                if (await data
                    .NextResultAsync(operationCancellationToken)
                    .ConfigureAwait(false))
                {
                    throw Unsupported("The comparison metadata returned another native result.");
                }
            }
            catch (Exception failure)
            {
                primary = failure;
            }

            primary = await owner
                .DisposeAsync(reader, primary)
                .ConfigureAwait(false);

            GraphReadCleanup.Throw(primary);
            owner.Validate(operationCancellationToken);
            RequireCurrent(_frame, _binding, _source, _role);
        }
    }
}
