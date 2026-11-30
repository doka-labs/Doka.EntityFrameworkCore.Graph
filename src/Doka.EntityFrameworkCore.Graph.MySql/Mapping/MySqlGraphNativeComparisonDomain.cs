namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphNativeColumnFacts
{
    /// <summary>Distinguishes proven dictionary comparison from the unchanged original parameter predicate.</summary>
    internal enum ComparisonRoute { OriginalParameter, Dictionary }

    /// <summary>Qualifies input storage without lending source-copy or row participation authority.</summary>
    internal sealed class ComparisonDomain : IDisposable
    {
        private readonly GraphBinding _binding;
        private readonly ProtectedColumns _columns;
        private readonly string _declaration;
        private readonly MySqlGraphMutationScope _frame;
        private readonly Profile _profile;
        private readonly IProperty _property;
        private readonly GraphRoleDescriptor _role;
        private readonly GraphSourceDescriptor _source;
        private bool _disposed;

        private ComparisonDomain(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            MySqlGraphOwnerImageInput first,
            ProtectedColumns columns,
            Profile profile,
            string declaration
        )
        {
            _frame = frame;
            _binding = binding;
            _source = first.Source;
            _role = first.OwnerRole;
            _property = first.Property;
            _columns = columns;
            _profile = profile;
            _declaration = declaration;
        }

        /// <summary>Gets only the genuinely created dictionary; original predicates need no scratch table.</summary>
        internal MySqlGraphTemporaryWorkspace.Table? Table { get; private set; }

        internal string SequenceColumn => _binding
            .Context
            .GetService<ISqlGenerationHelper>()
            .DelimitIdentifier("Sequence");

        internal string InputColumn => _binding
            .Context
            .GetService<ISqlGenerationHelper>()
            .DelimitIdentifier("Input");

        /// <summary>Revokes this borrowed schema plan; workspace cleanup retains native table ownership.</summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _frame.Execution.Release(2);
        }

        /// <summary>Creates one fixed comparison profile from an actual bound input and fresh child facts.</summary>
        internal static async ValueTask<ComparisonDomain> CreateTemporaryAsync(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            MySqlGraphOwnerImageInput firstInput,
            ProtectedColumns childColumns,
            MySqlGraphTemporaryWorkspace workspace,
            string role,
            CancellationToken cancellationToken
        )
        {
            RequireDefinition(frame, binding, cancellationToken);
            firstInput.RequireCurrent(frame, binding, firstInput.Source, firstInput.OwnerRole);
            var child = childColumns.RequireSource(frame, binding.Descriptor, firstInput.Source, firstInput.Property);
            frame.Execution.Retain(2);
            ComparisonDomain? domain = null;
            try
            {
                var profile = Classify(frame, firstInput, child);
                if (profile is not Profile.Original
                    && !(await frame
                            .GetRuntimeFactsAsync(cancellationToken)
                            .ConfigureAwait(false))
                        .Capabilities.SupportsNativeInputDictionary)
                {
                    profile = Profile.Original;
                }

                var declaration = Declaration(profile, child, binding.Context.GetService<ISqlGenerationHelper>());
                domain = new ComparisonDomain(frame, binding, firstInput, childColumns, profile, declaration);
                if (profile is not Profile.Original)
                {
                    domain.Table = await workspace
                        .CreateRoleAsync(role, declaration, cancellationToken)
                        .ConfigureAwait(false);

                    domain.RequireCurrent(frame, binding, firstInput.Source, firstInput.OwnerRole);
                    using var observation = frame.BeginNativeScalarObservation(cancellationToken);
                    var reader = new MySqlGraphNativeMetadataReader(frame);
                    await domain
                        .RequireNativeSchemaAsync(reader, child, cancellationToken)
                        .ConfigureAwait(false);

                    observation.RequireScalarCurrent(frame, cancellationToken);
                }

                firstInput.RequireCurrent(frame, binding, firstInput.Source, firstInput.OwnerRole);
                domain.RequireCurrent(frame, binding, firstInput.Source, firstInput.OwnerRole);

                return domain;
            }
            catch (Exception primary)
            {
                if (domain is null)
                {
                    GraphReadCleanup.Throw(
                        MySqlGraphMutationCleanup.Release(
                            frame.Boundary,
                            frame.Execution,
                            2,
                            primary));
                }
                else
                {
                    var cleanup = GraphReadCleanup.Capture(domain, null);
                    GraphReadCleanup.Throw(
                        cleanup is null
                            ? primary
                            : MySqlGraphMutationCleanup.Append(frame.Boundary, primary, cleanup));
                }

                throw;
            }
        }

        /// <summary>Rechecks every actual input; an unproved context stays on its original parameter route.</summary>
        internal ComparisonRoute Route(
            MySqlGraphOwnerImageInput input
        )
        {
            RequireInput(input);
            if (Table is null)
            {
                return ComparisonRoute.OriginalParameter;
            }

            var child = _columns.RequireSource(_frame, _binding.Descriptor, _source, _property);

            return Classify(_frame, input, child) == _profile
                ? ComparisonRoute.Dictionary
                : ComparisonRoute.OriginalParameter;
        }

        /// <summary>Replays the original bound native facets and value for either comparison route.</summary>
        internal MySqlGraphParameter Parameter(
            MySqlGraphOwnerImageInput input,
            string name
        )
        {
            RequireInput(input);

            return input.Parameter(name);
        }

        internal void RequireCurrent(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            GraphSourceDescriptor source,

            // WHY: The caller presents its owner; the check rejects one that is not this instance's own.
            // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Global
            GraphRoleDescriptor role
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!ReferenceEquals(frame, _frame)
                || !ReferenceEquals(binding, _binding)
                || !ReferenceEquals(source, _source)
                || !ReferenceEquals(role, _role))
            {
                throw Invariant("The comparison domain belongs to another actual frame or owner occurrence.");
            }

            RequireDefinition(frame, binding, CancellationToken.None);
            _ = _columns.RequireSource(frame, binding.Descriptor, source, _property);
            Table?.RequireColumns(frame, binding, _declaration);
        }

        private void RequireInput(
            MySqlGraphOwnerImageInput input
        )
        {
            RequireCurrent(_frame, _binding, _source, _role);
            input.RequireCurrent(_frame, _binding, _source, _role);
            if (!ReferenceEquals(input.Property, _property))
            {
                throw Invariant("The captured input belongs to another actual scalar owner field.");
            }
        }

        private static Profile Classify(
            MySqlGraphMutationScope frame,
            MySqlGraphOwnerImageInput input,
            Column child
        )
        {
            frame.Execution.Retain(1);
            try
            {
                var parameter = input.CreateParameter("comparisonProfile");
                var type = child.DataType.ToLowerInvariant();

                // WHY: Native constant comparison can round a decimal to the child's stored scale.
                // A dictionary field keeps the original fraction and changes which rows match.
                if (parameter.Value is decimal)
                {
                    return Profile.Original;
                }

                if (parameter is
                    {
                        Value: string,
                        MySqlDbType: MySqlDbType.VarChar
                        or MySqlDbType.VarString
                        or MySqlDbType.String
                        or MySqlDbType.TinyText
                        or MySqlDbType.Text
                        or MySqlDbType.MediumText
                        or MySqlDbType.LongText,
                    }
                    && type is "char" or "varchar" or "tinytext" or "text" or "mediumtext" or "longtext"
                    && StringComparer.OrdinalIgnoreCase.Equals(child.CharacterSet, "utf8mb4")
                    && child.Collation is not null)
                {
                    return Profile.Text;
                }

                if (parameter is
                    {
                        Value: byte[],
                        MySqlDbType: MySqlDbType.Binary
                        or MySqlDbType.VarBinary
                        or MySqlDbType.TinyBlob
                        or MySqlDbType.Blob
                        or MySqlDbType.MediumBlob
                        or MySqlDbType.LongBlob,
                    }
                    && type is "binary" or "varbinary" or "tinyblob" or "blob" or "mediumblob" or "longblob")
                {
                    return Profile.Binary;
                }

                if (type is "tinyint" or "smallint" or "mediumint" or "int" or "bigint" or "decimal"
                    && ExactNumeric(parameter))
                {
                    return Profile.Decimal;
                }

                // WHY: A stored field can change constant comparison context, as the actual YEAR oracle shows.
                return Profile.Original;
            }
            finally
            {
                frame.Execution.Release(1);
            }
        }

        private static bool ExactNumeric(
            MySqlParameter parameter
        ) => (parameter.Value, parameter.MySqlDbType) switch
        {
            (bool, MySqlDbType.Bool)
                or (sbyte, MySqlDbType.Byte)
                or (byte, MySqlDbType.UByte)
                or (short, MySqlDbType.Int16)
                or (ushort, MySqlDbType.UInt16)
                or (int, MySqlDbType.Int24 or MySqlDbType.Int32)
                or (uint, MySqlDbType.UInt24 or MySqlDbType.UInt32)
                or (long, MySqlDbType.Int64)
                or (ulong, MySqlDbType.UInt64)
                or (decimal, MySqlDbType.Decimal or MySqlDbType.NewDecimal) => true,
            _ => false,
        };

        private static string Declaration(
            Profile profile,
            Column child,
            ISqlGenerationHelper helper
        )
        {
            if (profile is Profile.Original)
            {
                return string.Empty;
            }

            var type = profile switch
            {
                Profile.Text => TextDeclaration(child),
                Profile.Binary => "LONGBLOB",
                Profile.Decimal => "DECIMAL(65,30)",

                // WHY: The original comparison profile returned before native declaration selection.
                Profile.Original => throw Invariant("The original comparison profile bypasses native declarations."),
                _ => throw Invariant("The comparison profile has no actual native declaration."),
            };

            return $$"""
                {{helper.DelimitIdentifier("Sequence")}} BIGINT NOT NULL PRIMARY KEY,
                {{helper.DelimitIdentifier("Input")}} {{type}} NULL,UNIQUE KEY
                 {{helper.DelimitIdentifier("InputIdentity")}} ({{helper.DelimitIdentifier("Input")}})
                """;
        }

        private static string TextDeclaration(
            Column child
        )
        {
            RequireDomainIdentifier(child.CharacterSet!);
            RequireDomainIdentifier(child.Collation!);

            return $$"""LONGTEXT CHARACTER SET {{child.CharacterSet}} COLLATE {{child.Collation}}""";
        }

        private async ValueTask RequireNativeSchemaAsync(
            MySqlGraphNativeMetadataReader owner,
            Column child,
            CancellationToken cancellationToken
        )
        {
            var table = Table ?? throw Invariant("A native dictionary requires its actual created table.");
            await ReadSchemaAsync(
                    $$"""SHOW FULL COLUMNS FROM {{table.Address}}""",
                    data =>
                    {
                        RequireHeader(
                            data,
                            [
                                "Field", "Type", "Collation", "Null", "Key", "Default", "Extra",
                                "Privileges", "Comment",
                            ]);
                    },
                    async (data, operationCancellationToken) =>
                    {
                        var count = 0;
                        while (await data
                            .ReadAsync(operationCancellationToken)
                            .ConfigureAwait(false))
                        {
                            owner.Validate(operationCancellationToken);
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
                    $$"""SHOW INDEX FROM {{table.Address}}""",
                    data =>
                    {
                        RequireHeader(
                            data,
                            [
                                "Table", "Non_unique", "Key_name", "Seq_in_index", "Column_name", "Collation",
                                "Cardinality", "Sub_part", "Packed", "Null", "Index_type", "Comment", "Index_comment",
                                "Ignored",
                            ]);
                    },
                    async (data, operationCancellationToken) =>
                    {
                        var seen = 0;
                        while (await data
                            .ReadAsync(operationCancellationToken)
                            .ConfigureAwait(false))
                        {
                            owner.Validate(operationCancellationToken);
                            var primary = data.GetString(2) == "PRIMARY";
                            var bit = primary
                                ? 1
                                : 2;

                            var nativeType = data.GetString(10);
                            var helper = _binding.Context.GetService<ISqlGenerationHelper>();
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
                    $$"""SHOW CREATE TABLE {{table.Address}}""",
                    data =>
                    {
                        if (data.FieldCount != 2
                            || data.GetName(0) != "Table"
                            || data.GetName(1) != "Create Table")
                        {
                            throw Unsupported("The actual comparison CREATE projection has an unexpected shape.");
                        }
                    },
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

            async ValueTask ReadSchemaAsync(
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

        private enum Profile { Original, Text, Binary, Decimal }
    }
}
