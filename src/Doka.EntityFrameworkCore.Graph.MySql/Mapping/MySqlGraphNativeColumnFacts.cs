namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Reads bounded typed native column facts without changing schema or selecting family policy.</summary>
internal static partial class MySqlGraphNativeColumnFacts
{
    // WHY: One bounded UNION avoids per-column round trips without letting a large model
    // produce an unbounded SQL statement and parameter collection.
    private const int MaximumBatch = 64;

    /// <summary>Reads the exact deduplicated addresses borrowed by an existing graph read session.</summary>
    internal static ValueTask<Column[]> ReadAsync(
        MySqlGraphSession session,
        IReadOnlyList<Address> addresses,
        CancellationToken cancellationToken
    ) => ReadCoreAsync(new MySqlGraphNativeMetadataReader(session), addresses, cancellationToken);

    /// <summary>Uses the same catalog reader on an existing native lease and its execution clock.</summary>
    internal static ValueTask<Column[]> ReadAsync(
        MySqlGraphSessionLease lease,
        GraphExecutionScope execution,
        IReadOnlyList<Address> addresses,
        CancellationToken cancellationToken
    ) => ReadCoreAsync(new MySqlGraphNativeMetadataReader(lease, execution), addresses, cancellationToken);

    /// <summary>Preserves the first mutation failure and records secondary disposal on its existing boundary.</summary>
    internal static ValueTask<Column[]> ReadAsync(
        MySqlGraphMutationScope scope,
        IReadOnlyList<Address> addresses,
        CancellationToken cancellationToken
    ) => ReadCoreAsync(new MySqlGraphNativeMetadataReader(scope), addresses, cancellationToken);

    private static async ValueTask<Column[]> ReadCoreAsync(
        MySqlGraphNativeMetadataReader owner,
        IReadOnlyList<Address> addresses,
        CancellationToken cancellationToken,
        MySqlGraphMutationScope? finiteStorage = null
    )
    {
        var columns = await ReadCatalogAsync(owner, addresses, cancellationToken)
            .ConfigureAwait(false);

        List<int>? finite = null;

        for (var index = 0; index < columns.Length; index++)
        {
            if (IsFinite(columns[index]))
            {
                (finite ??= []).Add(index);
            }
        }

        if (finite is null)
        {
            return columns;
        }

        owner.RequireTransaction();
        var facts = await owner
            .RuntimeFactsAsync(cancellationToken)
            .ConfigureAwait(false);

        var tables = new HashSet<(string? Schema, string Table)>();

        // WHY: ReadCoreAsync walks finite in stored order, completing each native operation before advancing.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < finite.Count; index++)
        {
            var address = addresses[finite[index]];

            if (tables.Add((address.Schema, address.Table)))
            {
                await ProtectMetadataAsync(owner, address, facts.IsMariaDb, cancellationToken)
                    .ConfigureAwait(false);

                await MySqlGraphNativeTableFacts
                    .RequirePermanentTableAsync(
                        owner,
                        StoreObjectIdentifier.Table(address.Table, address.Schema),
                        cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        // WHY: The first catalog read discovers which tables need metadata protection. A
        // concurrent ALTER may have changed a finite count before that protection was obtained.
        columns = await ReadCatalogAsync(owner, addresses, cancellationToken)
            .ConfigureAwait(false);

        try
        {
            for (var index = 0; index < columns.Length; index++)
            {
                var column = columns[index];

                if (!IsFinite(column))
                {
                    continue;
                }

                var address = addresses[index];

                if (!tables.Contains((address.Schema, address.Table)))
                {
                    throw Unsupported("A finite column appeared outside the protected metadata inventory.");
                }

                var observed = await ReadFiniteAsync(owner, address, column, finiteStorage, cancellationToken)
                    .ConfigureAwait(false);

                try
                {
                    columns[index] = column with
                    {
                        FiniteMembers = Array.AsReadOnly(observed.Members),
                        NativeFiniteMemberHex = observed.NativeHex,
                    };
                }
                catch (Exception primary)
                {
                    GraphReadCleanup.Throw(observed.NativeHex?.Release(primary) ?? primary);

                    throw;
                }
            }

            return columns;
        }
        catch (Exception primary)
        {
            GraphReadCleanup.Throw(ReleaseFiniteStorage(columns, primary));

            throw;
        }
    }

    private static async ValueTask<Column[]> ReadCatalogAsync(
        MySqlGraphNativeMetadataReader owner,
        IReadOnlyList<Address> addresses,
        CancellationToken cancellationToken
    )
    {
        owner.Validate(cancellationToken);
        var mapping = owner
                .Context
                .GetService<IRelationalTypeMappingSource>()
                .FindMapping(typeof(string))
            ?? throw Unsupported("Installed column qualification requires a mapped text parameter.");

        var columns = new Column?[addresses.Count];

        for (var offset = 0; offset < addresses.Count; offset += MaximumBatch)
        {
            var count = Math.Min(MaximumBatch, addresses.Count - offset);
            var parameters = new List<MySqlGraphParameter>(count * 3);
            var requests = new string[count];

            for (var index = 0; index < count; index++)
            {
                var position = offset + index;
                var suffix = position.ToString(CultureInfo.InvariantCulture);
                var address = addresses[position];
                parameters.Add(new MySqlGraphParameter("schema" + suffix, mapping, address.Schema, true));
                parameters.Add(new MySqlGraphParameter("table" + suffix, mapping, address.Table, false));
                parameters.Add(new MySqlGraphParameter("column" + suffix, mapping, address.ColumnName, false));
                requests[index] = $$"""
                    SELECT {{suffix}} AS positionId, COALESCE(@schema{{suffix}}, DATABASE()) AS schemaName,
                     @table{{suffix}} AS tableName, @column{{suffix}} AS columnName
                    """;
            }

            var sql = $$"""
                SELECT r.positionId, c.COLUMN_TYPE, c.DATA_TYPE, c.IS_NULLABLE, c.CHARACTER_SET_NAME,
                 c.COLLATION_NAME, c.CHARACTER_MAXIMUM_LENGTH, c.NUMERIC_PRECISION, c.NUMERIC_SCALE,
                 c.DATETIME_PRECISION FROM ({{string.Join(" UNION ALL ", requests)}}) AS r
                 INNER JOIN information_schema.COLUMNS AS c ON c.TABLE_SCHEMA = r.schemaName AND c.TABLE_NAME
                 = r.tableName AND c.COLUMN_NAME = r.columnName ORDER BY r.positionId
                """;

            RelationalDataReader? reader = null;
            Exception? failure = null;

            try
            {
                var dispatched = await owner
                    .ReadAsync(sql, parameters, cancellationToken)
                    .ConfigureAwait(false);

                reader = dispatched.Reader;
                var data = MySqlGraphNativeMetadataReader.RequireNativeProjection(dispatched.NativeReader);

                while (await data
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false))
                {
                    var position = data.GetInt32(0);

                    if (position < offset
                        || position >= offset + count
                        || columns[position] is not null)
                    {
                        throw Unsupported("Installed column qualification returned an ambiguous physical address.");
                    }

                    // WHY: The reader is not sequential, so ReadAsync has the row in memory and the synchronous getter
                    // does not block; the async overload would only add a state machine per cell.
                    // https://learn.microsoft.com/dotnet/api/system.data.common.dbdatareader.isdbnullasync
                    columns[position] = new Column(
                        data.GetString(1),
                        data.GetString(2),
                        data.GetString(3) == "YES",
                        data.IsDBNull(4)
                            ? null
                            : data.GetString(4),
                        data.IsDBNull(5)
                            ? null
                            : data.GetString(5),
                        data.IsDBNull(6)
                            ? null
                            : Convert.ToInt64(data.GetValue(6), CultureInfo.InvariantCulture),
                        data.IsDBNull(7)
                            ? null
                            : Convert.ToInt32(data.GetValue(7), CultureInfo.InvariantCulture),
                        data.IsDBNull(8)
                            ? null
                            : Convert.ToInt32(data.GetValue(8), CultureInfo.InvariantCulture),
                        data.IsDBNull(9)
                            ? null
                            : Convert.ToInt32(data.GetValue(9), CultureInfo.InvariantCulture));
                }

                for (var position = offset; position < offset + count; position++)
                {
                    if (columns[position] is null)
                    {
                        throw Unsupported(
                            "An installed identity or source column is missing from the physical schema.");
                    }
                }

                owner.Validate(cancellationToken);
            }
            catch (Exception primary)
            {
                failure = primary;
            }
            finally
            {
                // WHY: A failed read/validation and a failed actual disposal are independent
                // facts. An await-using finally would replace the originating exception.
                failure = await owner
                    .DisposeAsync(reader, failure)
                    .ConfigureAwait(false);
            }

            GraphReadCleanup.Throw(failure);

            owner.Validate(cancellationToken);
        }

        var result = new Column[columns.Length];

        for (var index = 0; index < result.Length; index++)
        {
            result[index] = columns[index]
                ?? throw Unsupported("An installed identity or source column is missing from the physical schema.");
        }

        return result;
    }

    private static async ValueTask ProtectMetadataAsync(
        MySqlGraphNativeMetadataReader owner,
        Address address,
        bool mariaDb,
        CancellationToken cancellationToken
    )
    {
        var helper = owner.Context.GetService<ISqlGenerationHelper>();
        var table = helper.DelimitIdentifier(address.Table, address.Schema);
        RelationalDataReader? reader = null;
        Exception? primary = null;

        try
        {
            // WHY: Bypassing the native query cache ensures the actual table is opened before
            // zero-limit optimization. Its retained MDL is not row participation or engine enlistment.
            var dispatched = await owner
                .ReadAsync(
                    $$"""
                    {{
                        (mariaDb
                            ? "SELECT SQL_NO_CACHE"
                            : "SELECT")
                    }} 1 FROM {{table}} LIMIT 0
                    """,
                    [],
                    cancellationToken)
                .ConfigureAwait(false);

            reader = dispatched.Reader;
            var data = MySqlGraphNativeMetadataReader.RequireNativeProjection(dispatched.NativeReader);

            if (data.FieldCount != 1
                || await data
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false)
                || await data
                    .NextResultAsync(cancellationToken)
                    .ConfigureAwait(false))
            {
                throw Unsupported("The actual metadata guard returned an unexpected result shape.");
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

    private static async ValueTask<(string[] Members, NativeFiniteHex? NativeHex)> ReadFiniteAsync(
        MySqlGraphNativeMetadataReader owner,
        Address address,
        Column column,
        MySqlGraphMutationScope? finiteStorage,
        CancellationToken cancellationToken
    )
    {
        if (!MySqlGraphFiniteTextFacetReader.TryReadCatalog(column.ColumnType, out var set, out var count)
            || set != StringComparer.OrdinalIgnoreCase.Equals(column.DataType, "set"))
        {
            throw Unsupported("The actual finite column has no complete bounded declaration count.");
        }

        var helper = owner.Context.GetService<ISqlGenerationHelper>();
        var facts = await owner
            .RuntimeFactsAsync(cancellationToken)
            .ConfigureAwait(false);

        if (!facts.IsMariaDb)
        {
            var table = helper.DelimitIdentifier(address.Table, address.Schema);
            var columnName = helper.DelimitIdentifier(address.ColumnName);

            return await ReadMySqlFiniteAsync(
                    owner,
                    table,
                    columnName,
                    column,
                    count,
                    set,
                    finiteStorage,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        var anchor = $$"""
            {{
                helper.DelimitIdentifier(address.Table, address.Schema)
            }}.{{helper.DelimitIdentifier(address.ColumnName)}}
            """;

        var assignment = set
            ? "CAST(1 AS UNSIGNED) << (n - 1)"
            : "n";

        var countText = count.ToString(CultureInfo.InvariantCulture);

        // WHY: One anchored declaration copies the real native TYPELIB once. Incremental result
        // consumption avoids one round trip or another TYPELIB copy per member, including SET bit63.
        // XOR with zero selects exact native bit conversion for TYPE OF variables. Arithmetic
        // addition would expose signed SET bit63 through floating conversion and unsigned clamping.
        var sql = $$"""
            BEGIN NOT ATOMIC DECLARE v TYPE OF {{anchor}}; DECLARE n INT UNSIGNED DEFAULT 1; WHILE n <=
             {{countText}} DO SET v = {{assignment}}; SELECT n, CAST(v ^ 0 AS UNSIGNED), HEX(CONVERT(v USING
             utf8mb4)), CHARSET(v), COLLATION(v), HEX(v); SET n = n + 1; END WHILE; SELECT {{countText}},
             @@in_transaction, DATABASE(), CONNECTION_ID(); END
            """;

        return await ReadFiniteCoreAsync(
                owner,
                column,
                count,
                set,
                sql,
                finiteStorage,
                cancellationToken)
            .ConfigureAwait(false);
    }

    private static async ValueTask<(string[] Members, NativeFiniteHex? NativeHex)> ReadFiniteCoreAsync(
        MySqlGraphNativeMetadataReader owner,
        Column column,
        int count,
        bool set,
        string sql,
        MySqlGraphMutationScope? finiteStorage,
        CancellationToken cancellationToken
    )
    {
        var members = new string[count];
        NativeFiniteHex? nativeHex = null;
        RelationalDataReader? reader = null;
        Exception? primary = null;

        try
        {
            if (finiteStorage is not null)
            {
                if (!ReferenceEquals(owner.Scope, finiteStorage))
                {
                    throw Unsupported("Finite native storage belongs to another actual metadata reader.");
                }

                nativeHex = NativeFiniteHex.Create(finiteStorage, count);
            }

            var dispatched = await owner
                .ReadAsync(sql, [], cancellationToken)
                .ConfigureAwait(false);

            reader = dispatched.Reader;
            var data = MySqlGraphNativeMetadataReader.RequireNativeProjection(dispatched.NativeReader);

            for (var index = 0; index < count; index++)
            {
                owner.Validate(cancellationToken);
                var ordinal = index + 1;
                var number = set
                    ? 1UL << index
                    : (ulong)ordinal;

                if (data.FieldCount != 6
                    || !await data
                        .ReadAsync(cancellationToken)
                        .ConfigureAwait(false)
                    || Convert.ToInt32(data.GetValue(0), CultureInfo.InvariantCulture) != ordinal
                    || Convert.ToUInt64(data.GetValue(1), CultureInfo.InvariantCulture) != number
                    || !StringComparer.OrdinalIgnoreCase.Equals(data.GetString(3), column.CharacterSet)
                    || !StringComparer.OrdinalIgnoreCase.Equals(data.GetString(4), column.Collation))
                {
                    throw Unsupported("The native finite observation differs from its complete ordered domain.");
                }

                // WHY: ASCII HEX transports UTF8 bytes even when Host character_set_results differs.
                // Strict UTF8 decoding rejects truncation rather than introducing replacement characters.
                members[index] = FiniteText.Encoding.GetString(Convert.FromHexString(data.GetString(2)));
                nativeHex?.Set(index, data.GetString(5));

                if (await data
                        .ReadAsync(cancellationToken)
                        .ConfigureAwait(false)
                    || !await data
                        .NextResultAsync(cancellationToken)
                        .ConfigureAwait(false))
                {
                    throw Unsupported("The native finite observation returned an incomplete member sequence.");
                }
            }

            if (data.FieldCount != 4
                || !await data
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false)
                || Convert.ToInt32(data.GetValue(0), CultureInfo.InvariantCulture) != count
                || !data.GetBoolean(1)
                || !StringComparer.Ordinal.Equals(data.GetString(2), owner.NativeConnection.Database)
                || Convert.ToInt64(data.GetValue(3), CultureInfo.InvariantCulture)
                != owner.NativeConnection.ServerThread
                || await data
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false))
            {
                throw Unsupported("The native finite observation lost its original active transaction or count.");
            }

            while (await data
                .NextResultAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                if (data.FieldCount != 0
                    || await data
                        .ReadAsync(cancellationToken)
                        .ConfigureAwait(false))
                {
                    throw Unsupported("The native finite observation returned an unexpected trailing result.");
                }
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

        if (primary is null)
        {
            try
            {
                owner.Validate(cancellationToken);
            }
            catch (Exception failure)
            {
                primary = failure;
            }
        }

        if (primary is not null)
        {
            GraphReadCleanup.Throw(nativeHex?.Release(primary) ?? primary);
        }

        return (members, nativeHex);
    }

    /// <summary>Reads fresh source domains under the caller's actual scalar observation and held locator.</summary>
    internal static ValueTask<ProtectedColumns> ReadProtectedAsync(
        MySqlGraphMutationScope frame,
        MySqlGraphMutationScope.NativeObservation observation,
        GraphBinding definition,
        GraphSourceDescriptor source,
        MySqlGraphNativeLocator locator,
        IReadOnlyList<IProperty> properties,
        CancellationToken cancellationToken
    ) => ProtectedColumns.ReadSourceAsync(
        frame,
        observation,
        definition,
        source,
        locator,
        properties,
        cancellationToken);

    /// <summary>Reuses the private qualifier's actual metadata loan and its one fresh column read.</summary>
    internal static ValueTask<ProtectedColumns> ReadProtectedAsync(
        MySqlGraphMutationScope frame,
        MySqlGraphMutationScope.NativeObservation observation,
        GraphBinding definition,
        GraphPrivateProofSchema.Binding binding,
        MySqlGraphPhysicalSource.Range heldRange,
        IReadOnlyList<IProperty> properties,
        CancellationToken cancellationToken
    ) => ProtectedColumns.ReadPrivateAsync(
        frame,
        observation,
        definition,
        binding,
        heldRange,
        properties,
        cancellationToken);

    private static void RequireObservation(
        MySqlGraphMutationScope frame,
        MySqlGraphMutationScope.NativeObservation observation,
        MySqlGraphNativeLocator locator,
        MySqlGraphPhysicalSource.Range? range,
        IEntityType metadata,
        CancellationToken cancellationToken
    )
    {
        if (range is null)
        {
            observation.RequireScalarCurrent(frame, cancellationToken);
        }
        else
        {
            observation.RequireMetadataCurrent(frame, range, metadata, cancellationToken);
        }

        locator.RequireCurrent(frame, metadata);
    }

    private static void RequireDefinition(
        MySqlGraphMutationScope frame,
        GraphBinding definition,
        CancellationToken cancellationToken
    )
    {
        frame.Validate(cancellationToken);
        definition.ValidateReferenceAddress();

        if (!ReferenceEquals(definition.Context, frame.Lease.Context)
            || !ReferenceEquals(definition.Descriptor.Workset.Model, frame.Lease.Context.Model))
        {
            throw Unsupported("Protected native facts require their actual current graph context and model.");
        }

        if (!ReferenceEquals(frame.Binding, definition))
        {
            frame.RequireHostBinding(definition);
        }
    }

    private static GraphPrivateProofSchema.Binding Canonical(
        GraphBinding definition,
        GraphPrivateProofSchema.Binding binding
    )
    {
        var canonical = GraphPrivateProofSchema.Bind(definition.Descriptor, binding.Owner);

        if (!ReferenceEquals(canonical.Storage, binding.Storage)
            || !ReferenceEquals(canonical.Source.Metadata, binding.Source.Metadata)
            || !canonical.Address.SequenceEqual(binding.Address)
            || !canonical.Components.SequenceEqual(binding.Components))
        {
            throw Unsupported("The private domain request differs from its actual shared schema binding.");
        }

        return canonical;
    }

    private static GraphMutationRejectedException Invariant(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);

    private static bool SameCopiedDomain(
        Column first,
        Column second
    ) => SameRepresentation(first, second)
        && StringComparer.OrdinalIgnoreCase.Equals(first.DataType, second.DataType)
        && first.Length == second.Length
        && first.Precision == second.Precision
        && first.Scale == second.Scale
        && first.TimePrecision == second.TimePrecision;

    private static bool SameForeignKeyDomain(
        Column first,
        Column second
    ) => SameCopiedDomain(first, second)
        || (StringComparer.OrdinalIgnoreCase.Equals(first.DataType, second.DataType)
            && first.DataType.ToLowerInvariant() is "char" or "varchar" or "binary" or "varbinary"
            && StringComparer.OrdinalIgnoreCase.Equals(first.CharacterSet, second.CharacterSet)
            && StringComparer.OrdinalIgnoreCase.Equals(first.Collation, second.Collation)
            && first.Precision == second.Precision
            && first.Scale == second.Scale
            && first.TimePrecision == second.TimePrecision
            && first.ColumnType.Contains("unsigned", StringComparison.OrdinalIgnoreCase)
            == second.ColumnType.Contains("unsigned", StringComparison.OrdinalIgnoreCase));

    private static bool SameEndpointComparisonDomain(
        Column first,
        Column second
    )
    {
        if (SameCopiedDomain(first, second))
        {
            return true;
        }

        if (!StringComparer.OrdinalIgnoreCase.Equals(first.DataType, second.DataType)
            || !StringComparer.OrdinalIgnoreCase.Equals(first.CharacterSet, second.CharacterSet)
            || !StringComparer.OrdinalIgnoreCase.Equals(first.Collation, second.Collation)
            || first.TimePrecision != second.TimePrecision
            || first.ColumnType.Contains("unsigned", StringComparison.OrdinalIgnoreCase)
            != second.ColumnType.Contains("unsigned", StringComparison.OrdinalIgnoreCase)
            || first.ColumnType.Contains("zerofill", StringComparison.OrdinalIgnoreCase)
            != second.ColumnType.Contains("zerofill", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return first.DataType.ToLowerInvariant() switch
        {
            "char" or "varchar" or "binary" or "varbinary" =>
                first.Precision == second.Precision && first.Scale == second.Scale,
            "decimal" or "numeric" => first.Length == second.Length && first.Precision == second.Precision,
            _ => false,
        };
    }

    private static bool IsFinite(
        Column column
    ) => column.DataType.Equals("enum", StringComparison.OrdinalIgnoreCase)
        || column.DataType.Equals("set", StringComparison.OrdinalIgnoreCase);

    internal static bool MatchesMappedColumn(
        Column column,
        IProperty property,
        bool nullable
    )
    {
        var mapping = property.GetRelationalTypeMapping();
        var type = MySqlGraphIdentityFacts.ScalarTypeNameBase(mapping) switch
        {
            "integer" => "int",
            "numeric" => "decimal",
            "bool" or "boolean" => "tinyint",
            var name => name,
        };

        var size = mapping.Size ?? property.GetMaxLength();
        var precision = mapping.Precision ?? property.GetPrecision();
        var scale = mapping.Scale ?? property.GetScale();
        var time = MySqlGraphIdentityFacts.TemporalPrecision(mapping);

        // WHY: The pinned Guid binary mapping declares binary(16) while its optional Size remains unset.
        var lengthMatches = size is not null
            ? column.Length == size
            : StringComparer.OrdinalIgnoreCase.Equals(column.ColumnType, mapping.StoreType);

        return column.Nullable == nullable
            && StringComparer.OrdinalIgnoreCase.Equals(column.DataType, type)
            && column.ColumnType.Contains("unsigned", StringComparison.OrdinalIgnoreCase)
            == mapping.StoreType.Contains("unsigned", StringComparison.OrdinalIgnoreCase)
            && (type is not ("char" or "varchar" or "binary" or "varbinary") || lengthMatches)
            && (type != "decimal"
                || ((precision is null || column.Precision == precision)
                    && (scale is null || column.Scale == scale)))
            && (time is null || column.TimePrecision == time)
            && (type is not ("enum" or "set")
                || (column.FiniteMembers is { } members
                    && MySqlGraphFiniteTextFacetReader.EquivalentMembers(mapping.StoreType, type == "set", members)));
    }

    internal static bool SameRepresentation(
        Column first,
        Column second
    ) => (IsFinite(first) || IsFinite(second)
            ? SameFiniteMembers(first, second)
            : StringComparer.OrdinalIgnoreCase.Equals(first.ColumnType, second.ColumnType))
        && StringComparer.OrdinalIgnoreCase.Equals(first.CharacterSet, second.CharacterSet)
        && StringComparer.OrdinalIgnoreCase.Equals(first.Collation, second.Collation);

    private static bool SameFiniteMembers(
        Column first,
        Column second
    )
    {
        if (!StringComparer.OrdinalIgnoreCase.Equals(first.DataType, second.DataType)
            || first.FiniteMembers is not { } left
            || second.FiniteMembers is not { } right
            || left.Count != right.Count)
        {
            return false;
        }

        // WHY: SameFiniteMembers keeps the existing first-match or first-failure exit while walking left.
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < left.Count; index++)
        {
            if (!StringComparer.Ordinal.Equals(left[index], right[index]))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Checks a column against its own captured declaration, never another family's source type.</summary>
    internal static bool MatchesDeclaredColumn(
        Column column,
        IProperty property,
        GraphNativePropertyFacts expected
    )
    {
        if (!MatchesMappedColumn(column, property, expected.IsNullable)
            || (expected.Collation is { } collation
                && !StringComparer.OrdinalIgnoreCase.Equals(column.Collation, collation))
            || (expected.CharacterSet is { } characterSet
                && !StringComparer.OrdinalIgnoreCase.Equals(column.CharacterSet, characterSet.Value)))
        {
            return false;
        }

        var type = MySqlGraphIdentityFacts.ScalarTypeNameBase(property.GetRelationalTypeMapping());

        if (type is "bit")
        {
            var mapping = property.GetRelationalTypeMapping();
            var width = mapping.Size ?? MySqlGraphIdentityFacts.DeclaredSize(mapping.StoreType);

            return width is not null && MySqlGraphIdentityFacts.DeclaredSize(column.ColumnType) == width;
        }

        // WHY: Capacity alone cannot establish an ENUM/SET domain. Label spelling, case and
        // declaration order remain significant even when a private family uses VARCHAR instead.
        return type is not ("enum" or "set")
            || (expected.ColumnType is { } declaration
                && column.FiniteMembers is { } members
                && MySqlGraphFiniteTextFacetReader.EquivalentMembers(declaration, type == "set", members));
    }

    private static Exception? ReleaseFiniteStorage(
        IEnumerable<Column?>? columns,
        Exception? primary
    )
    {
        if (columns is null)
        {
            return primary;
        }

        foreach (var column in columns)
        {
            // WHY: Installed preparation releases and clears its shared array before this cleanup visits it.
            if (column?.NativeFiniteMemberHex is NativeFiniteHex native)
            {
                primary = native.Release(primary);
            }
        }

        return primary;
    }

    private static GraphQueryException Unsupported(
        string message
    ) => new(GraphQueryFailureReason.UnsupportedCombination, message);

    /// <summary>Owns native domains read after an actual table capability, never logical row participation.</summary>
    internal sealed class ProtectedColumns : IDisposable
    {
        private readonly Dictionary<IProperty, HeldColumn> _columns;
        private readonly GraphBinding _definition;
        private readonly MySqlGraphMutationScope _frame;
        private readonly MySqlGraphNativeLocator _locator;
        private readonly GraphSourceDescriptor? _privateOwner;
        private readonly MySqlGraphPhysicalSource.Range? _range;
        private readonly long _retained;
        private readonly GraphSourceDescriptor _source;
        private readonly StoreObjectIdentifier _store;
        private bool _disposed;

        private ProtectedColumns(
            MySqlGraphMutationScope frame,
            GraphBinding definition,
            GraphSourceDescriptor source,
            MySqlGraphNativeLocator locator,
            MySqlGraphPhysicalSource.Range? range,
            GraphSourceDescriptor? privateOwner,
            StoreObjectIdentifier store,
            Dictionary<IProperty, HeldColumn> columns,
            long retained
        )
        {
            _frame = frame;
            _definition = definition;
            _source = source;
            _locator = locator;
            _range = range;
            _privateOwner = privateOwner;
            _store = store;
            _columns = columns;
            _retained = retained;
        }

        /// <summary>Revokes this witness and releases its owned metadata records after any frame outcome.</summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            Exception? failure = null;

            foreach (var column in _columns.Values)
            {
                if (column.Facts.NativeFiniteMemberHex is NativeFiniteHex native)
                {
                    failure = native.Release(failure);
                }
            }

            _columns.Clear();
            GraphReadCleanup.Throw(
                MySqlGraphMutationCleanup.Release(
                    _frame.Boundary,
                    _frame.Execution,
                    _retained,
                    failure));
        }

        internal static ValueTask<ProtectedColumns> ReadSourceAsync(
            MySqlGraphMutationScope frame,
            MySqlGraphMutationScope.NativeObservation observation,
            GraphBinding definition,
            GraphSourceDescriptor source,
            MySqlGraphNativeLocator locator,
            IReadOnlyList<IProperty> properties,
            CancellationToken cancellationToken
        )
        {
            RequireDefinition(frame, definition, cancellationToken);
            observation.RequireScalarCurrent(frame, cancellationToken);

            if (definition.Descriptor.Sources.All(candidate => !ReferenceEquals(candidate, source)))
            {
                throw Unsupported("A protected source domain requires its actual declared source.");
            }

            locator.RequireCurrent(frame, source.Metadata);

            return ReadAsync(
                frame,
                observation,
                definition,
                source,
                locator,
                null,
                null,
                properties,
                cancellationToken);
        }

        internal static ValueTask<ProtectedColumns> ReadPrivateAsync(
            MySqlGraphMutationScope frame,
            MySqlGraphMutationScope.NativeObservation observation,
            GraphBinding definition,
            GraphPrivateProofSchema.Binding binding,
            MySqlGraphPhysicalSource.Range heldRange,
            IReadOnlyList<IProperty> properties,
            CancellationToken cancellationToken
        )
        {
            RequireDefinition(frame, definition, cancellationToken);
            observation.RequireMetadataCurrent(frame, heldRange, binding.Source.Metadata, cancellationToken);

            return ReadAsync(
                frame,
                observation,
                definition,
                binding.Source,
                heldRange.RequireLocator(frame, binding.Source.Metadata),
                heldRange,
                binding,
                properties,
                cancellationToken);
        }

        private static async ValueTask<ProtectedColumns> ReadAsync(
            MySqlGraphMutationScope frame,
            MySqlGraphMutationScope.NativeObservation observation,
            GraphBinding definition,
            GraphSourceDescriptor source,
            MySqlGraphNativeLocator locator,
            MySqlGraphPhysicalSource.Range? range,
            GraphPrivateProofSchema.Binding? privateBinding,
            IReadOnlyList<IProperty> properties,
            CancellationToken cancellationToken
        )
        {
            if (properties.Count == 0)
            {
                throw Unsupported("A protected native domain requires at least one actual mapped column.");
            }

            var retained = checked(1L + properties.Count);
            frame.Execution.Retain(retained);
            Column[]? actual = null;

            try
            {
                var canonical = privateBinding is null
                    ? null
                    : Canonical(definition, privateBinding);

                source = canonical?.Source ?? source;
                var metadata = source.Metadata;
                var table = new MySqlGraphMutationTable(
                    metadata,
                    frame.Lease.Context.GetService<ISqlGenerationHelper>());

                locator.RequireCurrent(frame, table);
                var store = table.Store;
                var selected = properties.ToArray();
                List<Address> addresses = [];
                var positions = new int[selected.Length];
                var byColumn = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                var declarations = new GraphNativePropertyFacts[selected.Length];
                var seen = new HashSet<IProperty>(ReferenceEqualityComparer.Instance);

                for (var index = 0; index < selected.Length; index++)
                {
                    var property = selected[index];

                    if (!metadata
                            .GetProperties()
                            .Contains(property)
                        || !seen.Add(property)
                        || property.GetColumnName(store) is not { } column)
                    {
                        throw Unsupported("A protected column requires one exact source-property use on its table.");
                    }

                    declarations[index] = definition.Descriptor.NativeFacts?.Properties.SingleOrDefault(fact =>
                            fact.EntityName == property.DeclaringType.Name
                            && fact.PropertyName == property.Name
                            && fact.TableName == store.Name
                            && fact.Schema == store.Schema)
                        ?? throw Unsupported("The protected column has no captured native source declaration.");

                    if (declarations[index].ColumnName != column)
                    {
                        throw Unsupported("The observed native address differs from its exact captured column.");
                    }

                    if (!byColumn.TryGetValue(column, out var position))
                    {
                        position = addresses.Count;
                        byColumn.Add(column, position);
                        addresses.Add(new Address(store.Schema, store.Name, column));
                    }

                    positions[index] = position;
                }

                RequireObservation(frame, observation, locator, range, metadata, cancellationToken);
                actual = await ReadCoreAsync(
                        new MySqlGraphNativeMetadataReader(frame),
                        addresses,
                        cancellationToken,
                        frame)
                    .ConfigureAwait(false);

                RequireObservation(frame, observation, locator, range, metadata, cancellationToken);
                var columns = new Dictionary<IProperty, HeldColumn>(
                    selected.Length,
                    ReferenceEqualityComparer.Instance);

                for (var index = 0; index < selected.Length; index++)
                {
                    frame.Execution.AcquireTransition();
                    var column = actual[positions[index]];

                    if (!MatchesDeclaredColumn(column, selected[index], declarations[index]))
                    {
                        throw Unsupported("The fresh installed column differs from its captured native declaration.");
                    }

                    columns.Add(selected[index], new HeldColumn(addresses[positions[index]].ColumnName, column));
                }

                RequireDefinition(frame, definition, cancellationToken);
                RequireObservation(frame, observation, locator, range, metadata, cancellationToken);

                return new ProtectedColumns(
                    frame,
                    definition,
                    source,
                    locator,
                    range,
                    canonical?.Owner,
                    store,
                    columns,
                    retained);
            }
            catch (Exception primary)
            {
                GraphReadCleanup.Throw(
                    MySqlGraphMutationCleanup.Release(
                        frame.Boundary,
                        frame.Execution,
                        retained,
                        ReleaseFiniteStorage(actual, primary)));

                throw;
            }
        }

        /// <summary>Requires these same held native facts without granting participation or a proof baseline.</summary>
        internal void RequireCurrent(
            MySqlGraphMutationScope frame
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (!ReferenceEquals(frame, _frame))
            {
                throw Invariant("The protected native columns belong to another actual mutation frame.");
            }

            RequireDefinition(frame, _definition, CancellationToken.None);
            _locator.RequireCurrent(frame, _source.Metadata);
            _range?.RequireCurrent(frame);

            if (StoreObjectIdentifier.Create(_source.Metadata, StoreObjectType.Table) is not { } store
                || !_store.Equals(store)
                || _columns.Any(item => item.Key.GetColumnName(_store) != item.Value.Name))
            {
                throw Invariant("The protected native table or column address changed in the actual model.");
            }
        }

        internal Column RequireSource(
            MySqlGraphMutationScope frame,
            GraphBinding definition,
            IProperty property
        )
        {
            RequireSameDefinition(frame, definition);

            if (_range is not null)
            {
                throw Unsupported("A private native domain cannot replace an original source domain.");
            }

            return RequireColumn(property);
        }

        /// <summary>Requires the exact original source captured by this current binding envelope.</summary>
        internal Column RequireSource(
            MySqlGraphMutationScope frame,
            GraphModelDescriptor definition,
            GraphSourceDescriptor source,
            IProperty property
        )
        {
            RequireCurrent(frame);

            if (_range is not null
                || !ReferenceEquals(_definition.Descriptor, definition)
                || !ReferenceEquals(_source, source)
                || !source
                    .Metadata
                    .GetProperties()
                    .Contains(property))
            {
                throw Unsupported("The protected native column belongs to another original source or definition.");
            }

            return RequireColumn(property);
        }

        internal Column RequirePrivate(
            MySqlGraphMutationScope frame,
            GraphBinding definition,
            GraphPrivateProofSchema.Binding canonical,
            IProperty property
        )
        {
            RequireSameDefinition(frame, definition);

            if (_range is null
                || !ReferenceEquals(_privateOwner, canonical.Owner)
                || !ReferenceEquals(_source.Metadata, canonical.Source.Metadata)
                || !canonical.Address.Contains(property))
            {
                throw Unsupported("A private domain belongs to another actual shared schema coordinate.");
            }

            return RequireColumn(property);
        }

        private Column RequireColumn(
            IProperty property
        ) => _columns.TryGetValue(property, out var column)
            ? column.Facts
            : throw Unsupported("The protected native read did not observe the requested exact property.");

        private void RequireSameDefinition(
            MySqlGraphMutationScope frame,
            GraphBinding definition
        )
        {
            RequireCurrent(frame);

            if (!ReferenceEquals(_definition.Descriptor, definition.Descriptor))
            {
                throw Unsupported("The protected column belongs to another actual graph definition.");
            }
        }

        private readonly record struct HeldColumn(
            string Name,
            Column Facts
        );
    }

    /// <summary>Permits native read comparison through one canonical schema use and fresh held domains.</summary>
    /// <remarks>It grants neither write assignability, FK enforcement, row existence nor participation.</remarks>
    internal sealed class Relation : IDisposable
    {
        private readonly ProtectedColumns? _copiedColumns;
        private readonly ProtectedColumns _destinationColumns;
        private readonly MySqlGraphMutationScope _frame;
        private readonly ProtectedColumns _originColumns;
        private readonly bool _originNullable;
        private bool _disposed;

        private Relation(
            MySqlGraphMutationScope frame,
            IProperty origin,
            IProperty destination,
            bool originNullable,
            bool destinationNullable,
            ProtectedColumns originColumns,
            ProtectedColumns destinationColumns,
            ProtectedColumns? copiedColumns
        )
        {
            _frame = frame;
            Origin = origin;
            Destination = destination;
            _originNullable = originNullable;
            DestinationNullable = destinationNullable;
            _originColumns = originColumns;
            _destinationColumns = destinationColumns;
            _copiedColumns = copiedColumns;
        }

        internal IProperty Origin { get; }
        internal IProperty Destination { get; }
        internal bool DestinationNullable { get; }

        /// <summary>Revokes only this comparison token; the original held-domain owners remain borrowed.</summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _frame.Execution.Release(1);
        }

        /// <summary>Requires an exact copied address use selected from the actual shared schema.</summary>
        internal static Relation ForPrivateUse(
            MySqlGraphMutationScope frame,
            GraphBinding definition,
            GraphPrivateProofSchema.Binding binding,
            int coordinateIndex,
            int useIndex,
            ProtectedColumns sourceColumns,
            ProtectedColumns privateColumns
        )
        {
            RequireDefinition(frame, definition, CancellationToken.None);
            var canonical = Canonical(definition, binding);
            var projection = Project(canonical, coordinateIndex, useIndex, false);
            var origin = projection.Property
                ?? throw Unsupported("A literal private coordinate cannot borrow an observed column operand.");

            var destination = canonical.Origins[coordinateIndex].Stored;
            var first = sourceColumns.RequireSource(frame, definition, origin);
            var second = privateColumns.RequirePrivate(frame, definition, canonical, destination);

            if (!SameCopiedDomain(first, second))
            {
                throw Unsupported("The private coordinate differs from its actual copied native equality domain.");
            }

            return Create(
                frame,
                origin,
                destination,
                first.Nullable,
                second.Nullable,
                sourceColumns,
                privateColumns,
                null);
        }

        /// <summary>Checks an opposite endpoint's source, copied field and private field independently.</summary>
        internal static Relation ForReversedPrivateUse(
            MySqlGraphMutationScope frame,
            GraphBinding definition,
            GraphPrivateProofSchema.Binding binding,
            int coordinateIndex,
            int useIndex,
            ProtectedColumns sourceColumns,
            ProtectedColumns copiedColumns,
            ProtectedColumns privateColumns
        )
        {
            RequireDefinition(frame, definition, CancellationToken.None);
            var canonical = Canonical(definition, binding);
            var projection = Project(canonical, coordinateIndex, useIndex, true);
            var origin = projection.Property
                ?? throw Unsupported("A literal reversed coordinate has no observed native column operand.");

            var copied = projection.CopiedProperty
                ?? throw Unsupported("A reversed mapped coordinate lost its original copied native field.");

            var destination = canonical.Origins[coordinateIndex].Stored;
            var first = sourceColumns.RequireSource(frame, definition, origin);
            var middle = copiedColumns.RequireSource(frame, definition, copied);
            var second = privateColumns.RequirePrivate(frame, definition, canonical, destination);

            if (!SameCopiedDomain(middle, second))
            {
                throw Unsupported("The private coordinate differs from its original copied native field.");
            }

            if (projection.Origin is GraphPrivateProofSchema.ForeignKeyOrigin foreign)
            {
                RequireForeignKey(canonical, foreign);

                if (!ReferenceEquals(origin, foreign.Principal)
                    || !ReferenceEquals(copied, foreign.Dependent)
                    || !SameForeignKeyDomain(first, middle))
                {
                    throw Unsupported("The declared FK fields have incompatible actual native equality domains.");
                }
            }
            else if (projection.Origin is GraphPrivateProofSchema.EndpointOrigin
                ? !SameEndpointComparisonDomain(first, middle)
                : !SameCopiedDomain(first, middle))
            {
                throw Unsupported("The opposite endpoint requires qualified native comparison-domain compatibility.");
            }

            return Create(
                frame,
                origin,
                destination,
                first.Nullable,
                second.Nullable,
                sourceColumns,
                privateColumns,
                copiedColumns);
        }

        /// <summary>Derives only the inverse native equality permission from these same current witnesses.</summary>
        internal Relation Reverse()
        {
            RequireCurrent(_frame, Origin, Destination);

            return Create(
                _frame,
                Destination,
                Origin,
                DestinationNullable,
                _originNullable,
                _destinationColumns,
                _originColumns,
                _copiedColumns);
        }

        /// <summary>Requires this exact origin/destination pair and all original native domain lifetimes.</summary>
        internal void RequireCurrent(
            MySqlGraphMutationScope frame,

            // WHY: The caller presents its owner; the check rejects one that is not this instance's own.
            // ReSharper disable ParameterOnlyUsedForPreconditionCheck.Global
            IProperty origin,
            IProperty destination

            // ReSharper restore ParameterOnlyUsedForPreconditionCheck.Global
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (!ReferenceEquals(frame, _frame)
                || !ReferenceEquals(origin, Origin)
                || !ReferenceEquals(destination, Destination))
            {
                throw Invariant("The native comparison relation belongs to another frame or property pair.");
            }

            _originColumns.RequireCurrent(frame);
            _destinationColumns.RequireCurrent(frame);
            _copiedColumns?.RequireCurrent(frame);
        }

        private static Relation Create(
            MySqlGraphMutationScope frame,
            IProperty origin,
            IProperty destination,
            bool originNullable,
            bool destinationNullable,
            ProtectedColumns originColumns,
            ProtectedColumns destinationColumns,
            ProtectedColumns? copiedColumns
        )
        {
            frame.Execution.Retain(1);

            try
            {
                return new Relation(
                    frame,
                    origin,
                    destination,
                    originNullable,
                    destinationNullable,
                    originColumns,
                    destinationColumns,
                    copiedColumns);
            }
            catch (Exception primary)
            {
                GraphReadCleanup.Throw(
                    MySqlGraphMutationCleanup.Release(
                        frame.Boundary,
                        frame.Execution,
                        1,
                        primary));

                throw;
            }
        }

        private static GraphPrivateProofSchema.AddressProjection Project(
            GraphPrivateProofSchema.Binding canonical,
            int coordinateIndex,
            int useIndex,
            bool reversed
        )
        {
            if ((uint)coordinateIndex >= (uint)canonical.Origins.Count
                || (uint)useIndex >= (uint)canonical.Origins[coordinateIndex].Uses.Count)
            {
                throw Unsupported("A native relation requires one actual canonical address use.");
            }

            return GraphPrivateProofSchema.Project(canonical, coordinateIndex, useIndex, reversed);
        }

        private static void RequireForeignKey(
            GraphPrivateProofSchema.Binding binding,
            GraphPrivateProofSchema.ForeignKeyOrigin foreign
        )
        {
            var owner = binding.Owner ?? throw Unsupported("A private FK use has no actual declared owner.");
            var key = foreign.Key;
            var dependent = key
                .DependentForeignKey
                .Select(property => property.Metadata)
                .ToArray();

            var principal = key
                .PrincipalKey
                .Select(property => property.Metadata)
                .ToArray();

            var position = Array.IndexOf(dependent, foreign.Dependent);

            if (position < 0
                || principal.Length != dependent.Length
                || !ReferenceEquals(principal[position], foreign.Principal)
                || owner
                    .Metadata
                    .GetForeignKeys()
                    .All(candidate => !(candidate.Properties.SequenceEqual(dependent)
                        && candidate.PrincipalKey.Properties.SequenceEqual(principal)
                        && candidate.PrincipalEntityType.Name == key.PrincipalEntityName
                        && (key.NavigationName is null || candidate.DependentToPrincipal?.Name == key.NavigationName))))
            {
                throw Unsupported("The private use is not this owner's actual declared complete FK correspondence.");
            }
        }
    }

    private static class FiniteText
    {
        // WHY: Ordinary nonfinite qualification must not initialize a finite-only decoder.
        internal static readonly UTF8Encoding Encoding = new(false, true);
    }

    /// <summary>Identifies one actual physical column; null schema retains native DATABASE() semantics.</summary>
    internal readonly record struct Address(
        string? Schema,
        string Table,
        string ColumnName
    );

    /// <summary>Retains observed server facets without interpreting them as ownership or persistence proof.</summary>
    internal sealed record Column(
        string ColumnType,
        string DataType,
        bool Nullable,
        string? CharacterSet,
        string? Collation,
        long? Length,
        int? Precision,
        int? Scale,
        int? TimePrecision,
        IReadOnlyList<string>? FiniteMembers = null,
        IReadOnlyList<string>? NativeFiniteMemberHex = null
    );

    private sealed class NativeFiniteHex : IReadOnlyList<string>
    {
        private readonly MySqlGraphMutationScope _frame;
        private readonly string[] _values;
        private bool _released;

        private NativeFiniteHex(
            MySqlGraphMutationScope frame,
            int count
        )
        {
            _frame = frame;
            _values = new string[count];
        }

        public int Count => _values.Length;

        public string this[
            int index
        ]
        {
            get
            {
                ObjectDisposedException.ThrowIf(_released, this);

                return _values[index];
            }
        }

        public IEnumerator<string> GetEnumerator()
        {
            for (var index = 0; index < Count; index++)
            {
                yield return this[index];
            }
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        internal static NativeFiniteHex Create(
            MySqlGraphMutationScope frame,
            int count
        )
        {
            var retained = checked(1L + count);
            frame.Execution.Retain(retained);

            try
            {
                return new NativeFiniteHex(frame, count);
            }
            catch (Exception primary)
            {
                GraphReadCleanup.Throw(
                    MySqlGraphMutationCleanup.Release(
                        frame.Boundary,
                        frame.Execution,
                        retained,
                        primary));

                throw;
            }
        }

        internal void Set(
            int index,
            string value
        )
        {
            if (value.Length % 2 != 0
                || value.Any(character => !char.IsAsciiHexDigit(character)))
            {
                throw Unsupported("The original finite target bytes have no complete native HEX representation.");
            }

            _values[index] = value;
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
            Array.Clear(_values);

            return MySqlGraphMutationCleanup.Release(
                _frame.Boundary,
                _frame.Execution,
                checked(1L + _values.Length),
                primary);
        }
    }
}
