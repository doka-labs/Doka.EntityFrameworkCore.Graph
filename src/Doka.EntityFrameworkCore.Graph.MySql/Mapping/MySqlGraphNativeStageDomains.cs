namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphNativeColumnFacts
{
    /// <summary>Adopts one genuine temporary table after fresh domain and complete index observations.</summary>
    internal static ValueTask<StageDomains> ReadStageAsync(
        MySqlGraphMutationScope frame,
        GraphBinding binding,
        MySqlGraphObservedTable table,
        GraphObservedRelationLayout layout,
        ProtectedColumns sourceColumns,
        CancellationToken cancellationToken
    ) => StageDomains.ReadAsync(
        frame,
        binding,
        table,
        layout,
        sourceColumns,
        cancellationToken);

    private static async ValueTask<ShownColumn[]> ReadStageColumnsAsync(
        MySqlGraphNativeMetadataReader owner,
        MySqlGraphObservedTable table,
        StagePlan plan,
        CancellationToken cancellationToken
    )
    {
        var result = new ShownColumn[plan.Names.Length];
        var facts = await owner
            .RuntimeFactsAsync(cancellationToken)
            .ConfigureAwait(false);

        RelationalDataReader? reader = null;
        Exception? primary = null;
        try
        {
            var dispatched = await owner
                .ReadAsync($$"""SHOW FULL COLUMNS FROM {{table.Address}}""", [], cancellationToken)
                .ConfigureAwait(false);

            reader = dispatched.Reader;
            var data = MySqlGraphNativeMetadataReader.RequireNativeProjection(dispatched.NativeReader);
            RequireHeader(
                data,
                [
                    "Field", "Type", "Collation", "Null", "Key", "Default", "Extra",
                    "Privileges", "Comment",
                ]);

            var count = 0;
            while (await data
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                owner.Validate(cancellationToken);

                // WHY: The reader is not sequential, so ReadAsync has the row in memory and the synchronous getter does
                // not block; the async overload would only add a state machine per cell.
                // https://learn.microsoft.com/dotnet/api/system.data.common.dbdatareader.isdbnullasync
                if (count >= result.Length
                    || !StringComparer.Ordinal.Equals(data.GetString(0), plan.Names[count])
                    || data.GetString(3) is not ("YES" or "NO")
                    || data.IsDBNull(6))
                {
                    throw Unsupported("The original staging header has an unexpected field or native producer.");
                }

                var extra = data.GetString(6);

                // WHY: MySQL 8.4/9.7 SHOW on genuine TEMP tables reports literal NULL for no producer.
                // Native AUTO_INCREMENT/on-update/generated flags remain unchanged and are rejected below.
                extra = !facts.IsMariaDb && extra == "NULL"
                    ? string.Empty
                    : extra;

                var column = new ShownColumn(
                    data.GetString(0),
                    data.GetString(1),
                    data.IsDBNull(2)
                        ? null
                        : data.GetString(2),
                    data.GetString(3) == "YES",
                    data.IsDBNull(5)
                        ? null
                        : data.GetString(5),
                    extra);

                plan.RequireProducer(count, column, cancellationToken);
                result[count++] = column;
            }

            if (count != result.Length
                || await data
                    .NextResultAsync(cancellationToken)
                    .ConfigureAwait(false))
            {
                throw Unsupported("The actual staging header is missing fields or has an additional result.");
            }

            owner.Validate(cancellationToken);
        }
        catch (Exception failure)
        {
            primary = failure;
        }

        primary = await owner
            .DisposeAsync(reader, primary)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(primary);
        owner.Validate(cancellationToken);

        return result;
    }

    private static async ValueTask<(string[] Members, NativeFiniteHex? NativeHex)> ReadStageFiniteAsync(
        MySqlGraphNativeMetadataReader owner,
        MySqlGraphObservedTable table,
        string name,
        Column column,
        MySqlGraphMutationScope frame,
        CancellationToken cancellationToken
    )
    {
        if (!MySqlGraphFiniteTextFacetReader.TryReadCatalog(column.ColumnType, out var set, out var count)
            || set != StringComparer.OrdinalIgnoreCase.Equals(column.DataType, "set"))
        {
            throw Unsupported("The actual staging finite column has no complete declaration count.");
        }

        var helper = owner.Context.GetService<ISqlGenerationHelper>();
        var facts = await owner
            .RuntimeFactsAsync(cancellationToken)
            .ConfigureAwait(false);

        if (!facts.IsMariaDb)
        {
            return await ReadMySqlFiniteAsync(
                    owner,
                    table.Address,
                    helper.DelimitIdentifier(name),
                    column,
                    count,
                    set,
                    frame,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        var countText = count.ToString(CultureInfo.InvariantCulture);

        var identifierSql = helper.DelimitIdentifier(name);
        var addressSql = table.Address;
        var countTextSql = countText;
        var conditionSql = set
            ? "CAST(1 AS UNSIGNED) << (n-1)"
            : "n";

        var countTextSql2 = countText;
        var sql = $$"""
            BEGIN NOT ATOMIC DECLARE c CURSOR FOR SELECT {{identifierSql}} AS x
             FROM {{addressSql}}; BEGIN DECLARE v ROW TYPE OF c; DECLARE n INT UNSIGNED DEFAULT 1; WHILE n
             <= {{countTextSql}} DO SET v.x={{conditionSql}}; SELECT n,CAST(v.x ^ 0 AS UNSIGNED),HEX(CONVERT(v.x USING
             utf8mb4)),CHARSET(v.x),COLLATION(v.x),HEX(v.x); SET n=n+1; END WHILE; END; SELECT {{countTextSql2}},
            @@in_transaction,DATABASE(),CONNECTION_ID(); END
            """;

        return await ReadFiniteCoreAsync(
                owner,
                column,
                count,
                set,
                sql,
                frame,
                cancellationToken)
            .ConfigureAwait(false);
    }

    private static async ValueTask ReadStageIndexesAsync(
        MySqlGraphNativeMetadataReader owner,
        MySqlGraphObservedTable table,
        StagePlan plan,
        CancellationToken cancellationToken
    )
    {
        var seen = new ulong[plan.Indexes.Count];
        var helper = owner.Context.GetService<ISqlGenerationHelper>();
        var facts = await owner
            .RuntimeFactsAsync(cancellationToken)
            .ConfigureAwait(false);

        RelationalDataReader? reader = null;
        Exception? primary = null;
        try
        {
            var dispatched = await owner
                .ReadAsync($$"""SHOW INDEX FROM {{table.Address}}""", [], cancellationToken)
                .ConfigureAwait(false);

            reader = dispatched.Reader;
            var data = MySqlGraphNativeMetadataReader.RequireNativeProjection(dispatched.NativeReader);
            RequireIndexHeader(data, facts.IsMariaDb);
            while (await data
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                owner.Validate(cancellationToken);
                var index = plan.Indexes.FindIndex(candidate => candidate.Name == data.GetString(2));
                var position = data.GetInt32(3) - 1;
                if (index < 0
                    || !StringComparer.Ordinal.Equals(
                        helper.DelimitIdentifier(data.GetString(0)),
                        table.Address))
                {
                    throw Unsupported("The actual staging inventory has an unknown index or native table address.");
                }

                var expected = plan.Indexes[index];

                // WHY: The reader is not sequential, so ReadAsync has the row in memory and the synchronous getter does
                // not block; the async overload would only add a state machine per cell.
                // https://learn.microsoft.com/dotnet/api/system.data.common.dbdatareader.isdbnullasync
                if (position < 0
                    || position >= expected.Columns.Length
                    || position >= 32
                    || (seen[index] & (1UL << position)) != 0
                    || data.GetInt32(1)
                    != (expected.Unique
                        ? 0
                        : 1)
                    || data.IsDBNull(4)
                    || data.GetString(4) != expected.Columns[position]
                    || data.IsDBNull(5)
                    || data.GetString(5) != "A"
                    || !data.IsDBNull(7)
                    || data.GetString(10) != "BTREE"
                    || !IsUsableShownIndex(data, facts.IsMariaDb))
                {
                    throw Unsupported("An actual staging index is not its complete ordered full-value native tuple.");
                }

                seen[index] |= 1UL << position;
            }

            if (await data
                    .NextResultAsync(cancellationToken)
                    .ConfigureAwait(false)
                || plan
                    .Indexes
                    .Where((index, ordinal) => seen[ordinal] != (1UL << index.Columns.Length) - 1)
                    .Any())
            {
                throw Unsupported("The actual staging inventory is missing a complete required native index.");
            }

            owner.Validate(cancellationToken);
        }
        catch (Exception failure)
        {
            primary = failure;
        }

        primary = await owner
            .DisposeAsync(reader, primary)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(primary);
        owner.Validate(cancellationToken);
    }

    /// <summary>Checks each family's complete SHOW INDEX shape, including MySQL expression indexes.</summary>
    private static void RequireIndexHeader(
        MySqlDataReader reader,
        bool mariaDb
    )
    {
        if (mariaDb)
        {
            RequireHeader(
                reader,
                [
                    "Table", "Non_unique", "Key_name", "Seq_in_index", "Column_name", "Collation",
                    "Cardinality", "Sub_part", "Packed", "Null", "Index_type", "Comment", "Index_comment", "Ignored",
                ]);

            return;
        }

        RequireHeader(
            reader,
            [
                "Table", "Non_unique", "Key_name", "Seq_in_index", "Column_name", "Collation",
                "Cardinality", "Sub_part", "Packed", "Null", "Index_type", "Comment", "Index_comment", "Visible",
                "Expression",
            ]);
    }

    private static bool IsUsableShownIndex(
        MySqlDataReader reader,
        bool mariaDb
    ) => mariaDb
        ? reader.GetString(13) == "NO"
        : reader.GetString(13) == "YES" && reader.IsDBNull(14);

    private static void RequireHeader(
        MySqlDataReader reader,
        IReadOnlyList<string> names
    )
    {
        if (reader.FieldCount != names.Count)
        {
            throw Unsupported("The original staging metadata has an unexpected native field count.");
        }

        // WHY: RequireHeader checks names in stored order and stops at the first invalid coordinate.
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < names.Count; index++)
        {
            if (reader.GetName(index) != names[index])
            {
                throw Unsupported("The original staging metadata has an unexpected native field name.");
            }
        }
    }

    private static void AppendStageType(
        StringBuilder sql,
        Column column,
        MySqlGraphMutationScope frame,
        CancellationToken cancellationToken
    )
    {
        if (IsFinite(column))
        {
            if (column.NativeFiniteMemberHex is not { } bytes
                || column.FiniteMembers is not { } members
                || bytes.Count != members.Count)
            {
                throw Unsupported("A staged finite declaration requires its complete original native member bytes.");
            }

            sql
                .Append(column.DataType)
                .Append('(');

            for (var index = 0; index < bytes.Count; index++)
            {
                frame.Execution.Checkpoint(cancellationToken);
                if (index != 0)
                {
                    sql.Append(',');
                }

                sql
                    .Append("X'")
                    .Append(bytes[index])
                    .Append('\'');
            }

            sql.Append(')');
        }
        else
        {
            sql.Append(column.ColumnType);
        }

        if (column.CharacterSet is { } charset)
        {
            RequireDomainIdentifier(charset);
            sql
                .Append(" CHARACTER SET ")
                .Append(charset);
        }

        if (column.Collation is { } collation)
        {
            RequireDomainIdentifier(collation);
            sql
                .Append(" COLLATE ")
                .Append(collation);
        }
    }

    private static void RequireDomainIdentifier(
        string value
    )
    {
        if (value.Length == 0
            || value.Any(character => !char.IsAsciiLetterOrDigit(character) && character != '_'))
        {
            throw Unsupported("The observed native character domain has no closed identifier spelling.");
        }
    }

    /// <summary>Owns copied native domains without granting row participation or Host source permission.</summary>
    internal sealed partial class StageDomains : IDisposable
    {
        private readonly GraphBinding _binding;
        private readonly Column[] _columns;
        private readonly MySqlGraphMutationScope _frame;
        private readonly GraphObservedRelationLayout _layout;
        private readonly StagePlan? _plan;
        private readonly InstalledPreparation? _preparation;
        private readonly ProtectedColumns _source;
        private bool _disposed;

        private StageDomains(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            MySqlGraphObservedTable table,
            GraphObservedRelationLayout layout,
            ProtectedColumns source,
            StagePlan plan,
            Column[] columns
        )
        {
            _frame = frame;
            _binding = binding;
            Table = table;
            _layout = layout;
            _source = source;
            _plan = plan;
            _columns = columns;
        }

        internal MySqlGraphObservedTable Table { get; }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            var failure = _preparation?.Release(null);
            GraphReadCleanup.Throw(Release(_frame, Table, _plan, _columns, failure));
        }

        /// <summary>Creates only the exact native-domain image, then observes the genuine owned destination.</summary>
        internal static async ValueTask<StageDomains> CreateTemporaryAsync(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            GraphObservedRelationLayout layout,
            ProtectedColumns sourceColumns,
            MySqlGraphTemporaryWorkspace workspace,
            string role,
            CancellationToken cancellationToken
        )
        {
            var plan = StagePlan.Create(frame, binding, layout, sourceColumns, cancellationToken);
            MySqlGraphObservedTable? table = null;

            try
            {
                var actual = await workspace
                    .CreateRoleAsync(role, plan.Sql, cancellationToken)
                    .ConfigureAwait(false);

                table = MySqlGraphObservedTable.FromTemporary(frame, binding, actual);

                return await ReadCoreAsync(
                        frame,
                        binding,
                        table,
                        layout,
                        sourceColumns,
                        plan,
                        cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception primary)
            {
                GraphReadCleanup.Throw(Release(frame, table, plan, null, primary));

                throw;
            }
        }

        internal static async ValueTask<StageDomains> ReadAsync(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            MySqlGraphObservedTable table,
            GraphObservedRelationLayout layout,
            ProtectedColumns sourceColumns,
            CancellationToken cancellationToken
        )
        {
            StagePlan? plan = null;

            try
            {
                plan = StagePlan.Create(frame, binding, layout, sourceColumns, cancellationToken);

                return await ReadCoreAsync(
                        frame,
                        binding,
                        table,
                        layout,
                        sourceColumns,
                        plan,
                        cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception primary)
            {
                GraphReadCleanup.Throw(Release(frame, table, plan, null, primary));

                throw;
            }
        }

        private static async ValueTask<StageDomains> ReadCoreAsync(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            MySqlGraphObservedTable table,
            GraphObservedRelationLayout layout,
            ProtectedColumns source,
            StagePlan plan,
            CancellationToken cancellationToken
        )
        {
            Column[]? actual = null;

            try
            {
                RequireStage(
                    frame,
                    binding,
                    table,
                    layout,
                    source,
                    plan,
                    cancellationToken);

                using var observation = frame.BeginNativeScalarObservation(cancellationToken);
                var reader = new MySqlGraphNativeMetadataReader(frame);
                var shown = await ReadStageColumnsAsync(reader, table, plan, cancellationToken)
                    .ConfigureAwait(false);

                RequireStage(
                    frame,
                    binding,
                    table,
                    layout,
                    source,
                    plan,
                    cancellationToken);

                observation.RequireScalarCurrent(frame, cancellationToken);
                actual = new Column[layout.Fields.Count];

                for (var index = 0; index < actual.Length; index++)
                {
                    frame.Execution.AcquireTransition();
                    var original = plan.Sources[index];
                    var column = shown[index + 2];
                    var finite = IsFinite(original);
                    if (column.Nullable != original.Nullable
                        || !StringComparer.OrdinalIgnoreCase.Equals(column.Collation, original.Collation)
                        || (!finite && !StringComparer.OrdinalIgnoreCase.Equals(column.Type, original.ColumnType)))
                    {
                        throw Unsupported("An actual staging field differs from its protected original native domain.");
                    }

                    var observed = original with
                    {
                        ColumnType = column.Type,
                        Nullable = column.Nullable,
                        Collation = column.Collation,
                        FiniteMembers = null,
                        NativeFiniteMemberHex = null,
                    };

                    if (finite)
                    {
                        var values = await ReadStageFiniteAsync(
                                reader,
                                table,
                                column.Name,
                                observed,
                                frame,
                                cancellationToken)
                            .ConfigureAwait(false);

                        try
                        {
                            observed = observed with
                            {
                                FiniteMembers = Array.AsReadOnly(values.Members),
                                NativeFiniteMemberHex = values.NativeHex,
                            };
                        }
                        catch (Exception primary)
                        {
                            GraphReadCleanup.Throw(values.NativeHex?.Release(primary) ?? primary);

                            throw;
                        }

                        actual[index] = observed;
                        if (!SameCopiedDomain(original, observed)
                            || !original.NativeFiniteMemberHex!.SequenceEqual(observed.NativeFiniteMemberHex!))
                        {
                            throw Unsupported(
                                "The actual staged finite members differ from their complete native source bytes.");
                        }
                    }

                    actual[index] = observed;
                    observation.RequireScalarCurrent(frame, cancellationToken);
                    RequireStage(
                        frame,
                        binding,
                        table,
                        layout,
                        source,
                        plan,
                        cancellationToken);
                }

                await ReadStageIndexesAsync(reader, table, plan, cancellationToken)
                    .ConfigureAwait(false);

                observation.RequireScalarCurrent(frame, cancellationToken);
                RequireStage(
                    frame,
                    binding,
                    table,
                    layout,
                    source,
                    plan,
                    cancellationToken);

                return new StageDomains(
                    frame,
                    binding,
                    table,
                    layout,
                    source,
                    plan,
                    actual);
            }
            catch (Exception primary)
            {
                GraphReadCleanup.Throw(Release(frame, table, plan, actual, primary));

                throw;
            }
        }

        /// <summary>Requires this exact native image and its borrowed source lifetime on the original frame.</summary>
        internal void RequireCurrent(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            MySqlGraphObservedTable table,
            GraphObservedRelationLayout layout
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!ReferenceEquals(frame, _frame)
                || !ReferenceEquals(binding, _binding)
                || !ReferenceEquals(table, Table)
                || !ReferenceEquals(layout, _layout))
            {
                throw Invariant("The staged native domains belong to another actual frame, table or layout.");
            }

            if (_preparation is { } preparation)
            {
                preparation.RequireCurrent(frame, binding, table.RequireInstalled(frame, binding));
            }
            else
            {
                RequireStage(
                    frame,
                    binding,
                    table,
                    layout,
                    _source,
                    _plan ?? throw Invariant("The temporary stage lost its actual native image."),
                    CancellationToken.None);
            }
        }

        /// <summary>Returns the actual staged column for one exact original and carrier field use.</summary>
        internal Column RequireField(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            MySqlGraphObservedTable table,
            GraphObservedRelationLayout layout,
            IProperty origin,
            IProperty carrier
        )
        {
            RequireCurrent(frame, binding, table, layout);
            for (var index = 0; index < layout.Fields.Count; index++)
            {
                var field = layout.Fields[index];
                if (ReferenceEquals(field.Origin, origin)
                    && ReferenceEquals(field.Carrier, carrier))
                {
                    return _columns[index];
                }
            }

            throw Unsupported("The staging certificate did not observe this exact original and carrier field use.");
        }

        private static Exception? Release(
            MySqlGraphMutationScope frame,
            MySqlGraphObservedTable? table,
            StagePlan? plan,
            Column[]? columns,
            Exception? primary
        )
        {
            primary = ReleaseFiniteStorage(columns, primary);
            if (columns is not null)
            {
                Array.Clear(columns);
            }

            var cleanup = GraphReadCleanup.Capture(table, null);
            if (cleanup is not null)
            {
                primary = MySqlGraphMutationCleanup.Append(frame.Boundary, primary, cleanup);
            }

            return plan?.Release(primary) ?? primary;
        }

        private static void RequireStage(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            MySqlGraphObservedTable table,
            GraphObservedRelationLayout layout,
            ProtectedColumns source,
            StagePlan plan,
            CancellationToken cancellationToken
        )
        {
            plan.RequireCurrent(frame, binding, layout, source, cancellationToken);
            table
                .RequireTemporary(frame, binding)
                .RequireColumns(frame, binding, plan.Sql);
        }
    }

    private sealed record ShownColumn(
        string Name,
        string Type,
        string? Collation,
        bool Nullable,
        string? Default,
        string Extra
    );

    private sealed class StagePlan
    {
        private readonly GraphBinding _binding;
        private readonly MySqlGraphMutationScope _frame;
        private readonly GraphObservedRelationLayout _layout;
        private readonly long _retained;
        private readonly ProtectedColumns _source;
        private bool _released;

        private StagePlan(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            GraphObservedRelationLayout layout,
            ProtectedColumns source,
            long retained
        )
        {
            _frame = frame;
            _binding = binding;
            _layout = layout;
            _source = source;
            _retained = retained;
            Names = new string[checked(layout.Fields.Count + 2)];
            Sources = new Column[layout.Fields.Count];
        }

        internal string[] Names { get; }
        internal Column[] Sources { get; }
        internal List<StageIndex> Indexes { get; } = [];
        internal string Sql { get; private set; } = string.Empty;

        internal static StagePlan Create(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            GraphObservedRelationLayout layout,
            ProtectedColumns source,
            CancellationToken cancellationToken
        )
        {
            RequireDefinition(frame, binding, cancellationToken);
            layout.RequireDefinition(binding.Descriptor);
            var retained = checked(4L
                + 3L * layout.Fields.Count
                + layout.PrimaryKey.Count
                + layout.PrincipalKey.Count
                + layout.CanonicalKey.Count);

            frame.Execution.Retain(retained);
            StagePlan? plan = null;
            try
            {
                plan = new StagePlan(frame, binding, layout, source, retained);
                plan.RequireCurrent(frame, binding, layout, source, cancellationToken);
                var helper = binding.Context.GetService<ISqlGenerationHelper>();
                plan.Names[0] = layout.OperationId.Name;
                plan.Names[1] = layout.Sequence.Name;
                var sql = new StringBuilder();
                sql
                    .Append(helper.DelimitIdentifier(plan.Names[0]))
                    .Append(' ')
                    .Append(
                        layout.OperationId.GetRelationalTypeMapping()
                            .StoreType)
                    .Append(" NOT NULL,")
                    .Append(helper.DelimitIdentifier(plan.Names[1]))
                    .Append(" BIGINT NOT NULL");

                for (var index = 0; index < layout.Fields.Count; index++)
                {
                    frame.Execution.AcquireTransition();
                    var field = layout.Fields[index];
                    var column = source.RequireSource(frame, binding.Descriptor, layout.Source, field.Origin);
                    plan.Names[index + 2] = field.Carrier.Name;
                    plan.Sources[index] = column;
                    sql
                        .Append(',')
                        .Append(helper.DelimitIdentifier(field.Carrier.Name))
                        .Append(' ');

                    AppendStageType(sql, column, frame, cancellationToken);
                    sql.Append(
                        column.Nullable
                            ? " NULL"
                            : " NOT NULL");

                    if (column.DataType.Equals("timestamp", StringComparison.OrdinalIgnoreCase))
                    {
                        // WHY: The unused fixed value suppresses legacy automatic TIMESTAMP updates.
                        sql
                            .Append(" DEFAULT ")
                            .Append(MySqlGraphStageColumnPolicy.RequiredDefaultSql(column) ?? "NULL");
                    }
                }

                plan.Indexes.Add(new StageIndex("PRIMARY", true, [plan.Names[0], plan.Names[1]]));
                plan.AddIndex("Source", true, layout.PrimaryKey);
                plan.AddIndex("Principal", false, layout.PrincipalKey);
                plan.AddIndex("Canonical", false, layout.CanonicalKey);

                // WHY: Emit native staging indexes in planned sequence while retaining each declared column tuple.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var indexPosition = 0; indexPosition < plan.Indexes.Count; indexPosition++)
                {
                    var index = plan.Indexes[indexPosition];

                    sql
                        .Append(',')
                        .Append(
                            true switch
                            {
                                _ when index.Name == "PRIMARY" => "PRIMARY KEY",
                                _ when index.Unique => $$"""UNIQUE KEY {{helper.DelimitIdentifier(index.Name)}}""",
                                _ => $$"""KEY {{helper.DelimitIdentifier(index.Name)}}""",
                            })
                        .Append(" (")
                        .Append(string.Join(',', index.Columns.Select(helper.DelimitIdentifier)))
                        .Append(')');
                }

                plan.Sql = sql.ToString();
                plan.RequireCurrent(frame, binding, layout, source, cancellationToken);

                return plan;
            }
            catch (Exception primary)
            {
                GraphReadCleanup.Throw(
                    plan?.Release(primary)
                    ?? MySqlGraphMutationCleanup.Release(frame.Boundary, frame.Execution, retained, primary));

                throw;
            }
        }

        private void AddIndex(
            string name,
            bool unique,
            IReadOnlyList<int> fields
        )
        {
            if (fields.Count == 0)
            {
                return;
            }

            if (fields.Count > 32
                || fields.Any(index => index < 0 || index >= _layout.Fields.Count))
            {
                throw Unsupported("The complete staging index exceeds its exact native field inventory.");
            }

            var columns = fields
                .Select(index => Names[index + 2])
                .ToArray();

            if (Indexes.All(index => !index.Columns.SequenceEqual(columns)))
            {
                Indexes.Add(new StageIndex(name, unique, columns));
            }
        }

        internal void RequireCurrent(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            GraphObservedRelationLayout layout,
            ProtectedColumns source,
            CancellationToken cancellationToken
        )
        {
            ObjectDisposedException.ThrowIf(_released, this);
            RequireDefinition(frame, binding, cancellationToken);
            if (!ReferenceEquals(frame, _frame)
                || !ReferenceEquals(binding, _binding)
                || !ReferenceEquals(layout, _layout)
                || !ReferenceEquals(source, _source)
                || layout.PrimaryKey.Count == 0
                || layout.Fields.Count == 0)
            {
                throw Unsupported("The staging layout lost its actual declared source and purpose metadata.");
            }

            layout.RequireDefinition(binding.Descriptor);
            source.RequireCurrent(frame);

            // WHY: Require every copied field against the same current source-column owner before staging use.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var fieldIndex = 0; fieldIndex < layout.Fields.Count; fieldIndex++)
            {
                var field = layout.Fields[fieldIndex];

                _ = source.RequireSource(frame, binding.Descriptor, layout.Source, field.Origin);
            }
        }

        internal void RequireProducer(
            int ordinal,
            ShownColumn column,
            CancellationToken cancellationToken
        )
        {
            if (column.Extra != string.Empty)
            {
                throw Unsupported("The actual staging field has a generated, automatic or update producer.");
            }

            if (ordinal < 2)
            {
                var mapping = (ordinal == 0
                    ? _layout.OperationId
                    : _layout.Sequence).GetRelationalTypeMapping();

                var matches = ordinal == 0
                    ? StringComparer.OrdinalIgnoreCase.Equals(column.Type, mapping.StoreType)
                    : column.Type is "bigint" or "bigint(20)";

                if (!matches
                    || column.Nullable
                    || column.Collation is not null
                    || column.Default is not null)
                {
                    throw Unsupported("The actual staging operation or sequence domain differs from its mapping.");
                }

                return;
            }

            if (!MySqlGraphStageColumnPolicy.MatchesNativeProducer(
                Sources[ordinal - 2],
                column.Default,
                column.Extra,
                string.Empty,
                _frame.Execution,
                cancellationToken))
            {
                throw Unsupported("The actual staging field differs from its closed unused-default policy.");
            }
        }

        internal Exception? Release(
            Exception? primary
        )
        {
            if (_released)
            {
                return primary;
            }

            _released = true;
            Array.Clear(Sources);
            Array.Clear(Names);
            Indexes.Clear();
            Sql = string.Empty;

            return MySqlGraphMutationCleanup.Release(_frame.Boundary, _frame.Execution, _retained, primary);
        }
    }

    private sealed record StageIndex(
        string Name,
        bool Unique,
        string[] Columns
    );
}
