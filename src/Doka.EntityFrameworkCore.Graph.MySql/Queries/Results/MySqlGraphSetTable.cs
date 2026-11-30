namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Owns finite native result tuples under temporary or explicitly installed operation storage.</summary>
internal sealed class MySqlGraphSetTable : GraphRelationalSetStorage
{
    private static readonly string[] s_ownerColumns = ["OperationId"];
    private static readonly string[] s_completeColumns = ["Direct", "Kind", "EffectOperation", "EffectKind"];
    private static readonly string[] s_installedPrefixColumns = ["OperationId", "Sequence"];
    private static readonly string[] s_transientPrefixColumns = ["Sequence"];

    private static readonly ConditionalWeakTable<GraphExecutionScope, ProducerSlots> s_producers = new();
    private readonly MySqlGraphWorksetContext _context;

    private readonly GraphKeyDescriptor? _graphKey;

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private readonly object?[] _graphParts;
    private readonly bool _installed;
    private readonly HashSet<Expression> _knownRoots = new(ReferenceEqualityComparer.Instance);
    private readonly Guid _operation = Guid.NewGuid();
    private readonly string _parameterPrefix;
    private readonly string _producerRole;
    private readonly Dictionary<string, Role> _roles = new(StringComparer.Ordinal);
    private readonly MySqlGraphTemporaryWorkspace _workspace;
    private bool _disposed;
    private string? _ownerAddress;
    private bool _ownerClaimed;
    private bool _ownerReserved;
    private bool _ownerUncertain;
    private bool _published;
    private long _retained;

    internal MySqlGraphSetTable(
        MySqlGraphSession session,
        GraphInstanceKey graphKey
    )
    {
        Session = session;
        _context = MySqlGraphWorksetContext.ForQuery(session);
        _workspace = new MySqlGraphTemporaryWorkspace(_context);
        Metadata = session.Descriptor.Workset.RequireResult(session.Descriptor);
        _graphKey = MySqlGraphWorksetModelPolicy.GraphKey(session.Descriptor);
        _graphParts = _graphKey is null
            ? []
            : graphKey.Split(_graphKey);

        _installed = session.Descriptor.Workset.IsInstalled;
        _producerRole = "r"
            + s_producers
                .GetValue(session.Execution, static _ => new ProducerSlots())
                .Claim()
                .ToString(CultureInfo.InvariantCulture);

        _parameterPrefix = _producerRole + "_";
        session.Execution.Retain(1);
    }

    internal override IReadOnlySet<Expression> KnownRoots => _knownRoots;
    internal override IEntityType Metadata { get; }

    private MySqlGraphSession Session { get; }

    internal override void Publish() => _published = true;

    internal override string Quote(
        string name
    ) => Session
        .Context
        .GetService<ISqlGenerationHelper>()
        .DelimitIdentifier(name);

    internal override ValueTask<string> CreateAsync(
        CancellationToken cancellationToken
    ) => CreateLookupAsync([], cancellationToken);

    /// <inheritdoc />
    internal override async ValueTask<string> CreateLookupAsync(
        IReadOnlyList<IReadOnlyList<string>> tuples,
        CancellationToken cancellationToken
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _context.Validate(cancellationToken);

        if (tuples.Any(tuple => tuple.Count == 0
            || tuple
                .Distinct(StringComparer.Ordinal)
                .Count()
            != tuple.Count
            || tuple.Any(column => Metadata.FindProperty(column) is null)))
        {
            throw new InvalidOperationException("A result lookup requires complete distinct declared coordinates.");
        }

        string address;

        if (_installed)
        {
            await ClaimInstalledAsync(cancellationToken)
                .ConfigureAwait(false);

            if (_roles.Count >= GraphWorksetDescriptor.ResultRoles.Count)
            {
                throw new InvalidOperationException("The finite installed result role inventory is exhausted.");
            }

            var name = Session.Descriptor.Workset.ResultStorageEntityName(
                GraphWorksetDescriptor.ResultRoles[_roles.Count]);

            address = Address(Session.Descriptor.Workset.Model.FindEntityType(name)!);
        }
        else
        {
            List<string> fields = [];

            foreach (var property in Metadata.GetProperties())
            {
                var identifierSql = Quote(property.Name);
                var storeTypeSql = property.GetRelationalTypeMapping()
                    .StoreType;

                var sql = $$"""
                    {{identifierSql}} {{storeTypeSql}}
                    """;

                if (property.Name.Length > 1
                    && int.TryParse(property.Name.AsSpan(1), out var index))
                {
                    var key = true switch
                    {
                        _ when property.Name[0] == 'G' => _graphKey!,
                        _ when property.Name[0] == 'E' => Session.Descriptor.Sources
                            .First(source => source.Kind is GraphSourceKind.Edge)
                            .Key!,
                        _ => MySqlGraphWorksetModelPolicy.NodeKey(Session.Descriptor),
                    };

                    var native = MySqlGraphWorksetModelPolicy.Native(key.Components[index]);

                    if (native.Collation is { } collation)
                    {
                        sql += $$""" COLLATE {{Quote(collation)}}""";
                    }
                    else if (native.CharacterSet is { } charset)
                    {
                        sql += $$""" CHARACTER SET {{Quote(charset.Value)}}""";
                    }
                }

                sql += true switch
                {
                    _ when property.Name == "Sequence" => " NOT NULL PRIMARY KEY",
                    _ when property.IsNullable => " NULL",
                    _ => " NOT NULL",
                };

                fields.Add(sql);
            }

            List<string> reference = [];
            var eligible = new bool[tuples.Count];

            for (var index = 0; index < tuples.Count; index++)
            {
                var tuple = tuples[index];
                eligible[index] = await MySqlGraphWorksetModelPolicy
                    .QualifyResultLookupAsync(
                        Session,
                        Metadata,
                        tuple,
                        cancellationToken)
                    .ConfigureAwait(false);

                if (!eligible[index])
                {
                    reference.Add($$""" /* unindexed reference lookup: {{string.Join(",", tuple)}} */""");
                }
            }

            var covers = GraphResultLookupLayout.Covers(tuples, eligible);

            // WHY: Append each qualified covering tuple's KEY declaration using its original stable purpose position.
            // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
            for (var coverIndex = 0; coverIndex < covers.Count; coverIndex++)
            {
                var index = covers[coverIndex];

                fields.Add(
                    $$"""
                    KEY {{Quote(GraphResultLookupLayout.Name(index))}} ({{
                        string.Join(
                            ", ",
                            tuples[index]
                                .Select(Quote))
                    }})
                    """);
            }

            var table = await _workspace
                .CreateRoleAsync(
                    _producerRole
                    + "_"
                    + _roles.Count.ToString(CultureInfo.InvariantCulture),
                    $$"""{{string.Join(", ", fields)}}{{string.Concat(reference)}}""",
                    cancellationToken)
                .ConfigureAwait(false);

            address = table.Address;
        }

        _roles.Add(address, new Role());

        return address;
    }

    internal override string RelationSql(
        string table
    )
    {
        RequireRole(table);

        return $$"""
            SELECT {{
                string.Join(
                    ", ",
                    Metadata
                        .GetProperties()
                        .Select(property => Quote(property.Name)))
            }} FROM {{table}} WHERE {{ScopePredicate()}}
            """;
    }

    internal override IQueryable<Dictionary<string, object>> Root(
        string table
    ) => RootSql(RelationSql(table));

    /// <summary>Borrows native scope values only for an actual live role of this result owner.</summary>
    internal IReadOnlyList<MySqlGraphParameter> ReadParameters(
        string table,
        CancellationToken cancellationToken
    )
    {
        _ = RequireRole(table);
        _context.Validate(cancellationToken);

        return ScopeParameters()
            .AsReadOnly();
    }

    internal override IQueryable<Dictionary<string, object>> RootSql(
        string sql
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var query = Session
            .Context
            .Set<Dictionary<string, object>>(Metadata.Name)
            .FromSqlRaw(sql, MySqlGraphSourceQuery.NativeParameters(Session, ScopeParameters()))
            .AsNoTracking();

        if (_published)
        {
            new RootReceipts(_knownRoots).Visit(query.Expression);
        }

        return query;
    }

    // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them as
    // object.
    internal override async ValueTask AppendAsync(
        string table,
        IReadOnlyList<string> columns,
        IReadOnlyList<object?[]> rows,
        CancellationToken cancellationToken
    )
    {
        var role = RequireRole(table);

        if (rows.Count == 0)
        {
            return;
        }

        if (columns
                .Distinct(StringComparer.Ordinal)
                .Count()
            != columns.Count
            || columns.Any(column => Metadata.FindProperty(column) is null
                || column == "Sequence"
                || column.StartsWith('G'))
            || rows.Any(row => row.Length < columns.Count))
        {
            throw new InvalidOperationException("A result batch must use its actual finite payload columns.");
        }

        Session.Execution.Retain(rows.Count);
        _retained += rows.Count;
        var parameters = ScopeParameters();
        var payload = CompleteColumns(columns);
        var insertedColumns = PrefixColumns()
            .Concat(payload)
            .ToArray();

        var values = new string[rows.Count];
        var before = role.Sequence;
        _ = checked(before + rows.Count);
        var properties = new IProperty[payload.Length];
        var uniformNames = new string?[payload.Length];

        for (var component = 0; component < payload.Length; component++)
        {
            var property = Metadata.FindProperty(payload[component])!;
            properties[component] = property;
            var mapping = property.GetRelationalTypeMapping();
            object? uniform;
            bool reusable;

            if (component < columns.Count)
            {
                reusable = GraphUniformBatchColumn.TryGet(mapping, rows, component, out uniform);
            }
            else
            {
                uniform = DefaultValue(property);
                reusable = GraphUniformBatchColumn.CanReuseValue(mapping, uniform);
            }

            // WHY: Identical model scalars in one column can share their original typed input.
            // The common helper rejects custom converters and mutable/wrapper values; all
            // other cells retain their individual binding and the complete native command seal.
            if (reusable)
            {
                var name = _parameterPrefix + "u" + component.ToString(CultureInfo.InvariantCulture);
                uniformNames[component] = $$"""@{{name}}""";
                parameters.Add(new MySqlGraphParameter(name, mapping, uniform, property.IsNullable));
            }
        }

        var sequenceProperty = Metadata.FindProperty("Sequence")!;

        for (var index = 0; index < rows.Count; index++)
        {
            var sequence = _parameterPrefix + "s" + index.ToString(CultureInfo.InvariantCulture);
            parameters.Add(
                new MySqlGraphParameter(
                    sequence,
                    sequenceProperty.GetRelationalTypeMapping(),
                    checked(before + index + 1),
                    false));

            var names = PrefixValues($$"""@{{sequence}}""")
                .ToList();

            for (var component = 0; component < payload.Length; component++)
            {
                if (uniformNames[component] is { } shared)
                {
                    names.Add(shared);

                    continue;
                }

                var name = _parameterPrefix
                    + "v"
                    + index.ToString(CultureInfo.InvariantCulture)
                    + "c"
                    + component.ToString(CultureInfo.InvariantCulture);

                names.Add($$"""@{{name}}""");
                var property = properties[component];
                var value = component < columns.Count
                    ? rows[index][component]
                    : DefaultValue(property);

                parameters.Add(
                    new MySqlGraphParameter(
                        name,
                        property.GetRelationalTypeMapping(),
                        value,
                        property.IsNullable));
            }

            values[index] = $$"""({{string.Join(", ", names)}})""";
        }

        await ExecuteExactAsync(
                $$"""
                INSERT INTO {{table}} ({{
                    string.Join(", ", insertedColumns.Select(Quote))
                }}) VALUES {{string.Join(", ", values)}}
                """,
                parameters,
                affected =>
                {
                    if (affected != rows.Count)
                    {
                        throw new InvalidOperationException("A native result batch changed its actual cardinality.");
                    }

                    role.Sequence = checked(before + affected);
                    role.Count = checked(role.Count + affected);
                },
                cancellationToken)
            .ConfigureAwait(false);
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private static object DefaultValue(
        IProperty property
    ) => true switch
    {
        _ when property.ClrType.IsEnum => Enum.ToObject(property.ClrType, 0),
        _ when property.ClrType == typeof(long) => 0L,
        _ => 0,
    };

    internal override async ValueTask<long> CompactAsync(
        string source,
        string target,
        IReadOnlyList<string> identity,
        long maximumRows,
        CancellationToken cancellationToken,
        string? except = null,
        bool limitOrigins = false
    )
    {
        _ = RequireRole(source);
        var role = RequireRole(target);
        _ = checked(role.Sequence + maximumRows);
        Session.Execution.Retain(maximumRows);
        _retained += maximumRows;
        long actual = 0;
        var parameters = ScopeParameters();
        var position = _parameterPrefix + "base";
        parameters.Add(
            new MySqlGraphParameter(
                position,
                Metadata.FindProperty("Sequence")!.GetRelationalTypeMapping(),
                role.Sequence,
                false));

        var selected = identity
            .Select(name => $$"""{{Quote("candidate")}}.{{Quote(name)}}""")
            .ToArray();

        var selectedSql = string.Join(", ", selected);
        var excluded = except is null
            ? ""
            : $$"""
             WHERE NOT EXISTS (SELECT 1 FROM ({{RelationSql(except)}}) AS {{Quote("known")}} WHERE {{
                 string.Join(
                     " AND ",
                     identity.Select(name =>
                         $$"""{{Quote("known")}}.{{Quote(name)}} = {{Quote("candidate")}}.{{Quote(name)}}"""))
             }})
            """;

        var originLimited = limitOrigins && except is not null;
        var from = originLimited
            ? GraphResultOriginLimit.From(
                RelationSql(source),
                RelationSql(except!),
                identity,
                Quote)
            : $$"""({{RelationSql(source)}}) AS {{Quote("candidate")}}""";

        excluded = originLimited
            ? GraphResultOriginLimit.Predicate(Quote)
            : excluded;

        var sequence = $$"""ROW_NUMBER() OVER (ORDER BY {{selectedSql}}) + @{{position}}""";
        var payload = CompleteColumns(identity);
        var values = PrefixValues(sequence)
            .Concat(selected)
            .Concat(
                payload
                    .Skip(identity.Count)
                    .Select(column =>
                        column switch
                        {
                            "Direct" => originLimited switch
                            {
                                true => $$"""{{Quote("candidate")}}.{{Quote("Direct")}}""",
                                _ => $$"""MAX({{Quote("candidate")}}.{{Quote("Direct")}})""",
                            },
                            _ => "0",
                        }));

        await ExecuteExactAsync(
                $$"""
                INSERT INTO {{target}} ({{
                    string.Join(
                        ", ",
                        PrefixColumns()
                            .Concat(payload)
                            .Select(Quote))
                }}) SELECT {{string.Join(", ", values)}}
                 FROM {{from}}{{excluded}}{{
                     (originLimited
                         ? ""
                         : $$""" GROUP BY {{selectedSql}}""")
                 }}
                """,
                parameters,
                affected =>
                {
                    if (affected < 0
                        || affected > maximumRows)
                    {
                        throw new InvalidOperationException("Native result distinct returned an impossible count.");
                    }

                    actual = affected;
                    role.Sequence = checked(role.Sequence + actual);
                    role.Count = checked(role.Count + actual);
                    Session.Execution.Release(maximumRows - actual);
                    _retained -= maximumRows - actual;
                },
                cancellationToken)
            .ConfigureAwait(false);

        return actual;
    }

    /// <inheritdoc />
    internal override async ValueTask MergeDirectAsync(
        string source,
        string target,
        IReadOnlyList<string> identity,
        CancellationToken cancellationToken
    )
    {
        var candidates = RequireRole(source);
        var role = RequireRole(target);

        if (candidates.Count == 0
            || role.Count == 0)
        {
            return;
        }

        var match = string.Join(
            " AND ",
            identity.Select(column => $$"""
                {{Quote("candidate")}}.{{Quote(column)}} = {{target}}.{{Quote(column)}}
                """));

        await ExecuteExactAsync(
                $$"""
                UPDATE {{target}} SET {{Quote("Direct")}} = 1 WHERE {{ScopePredicate()}} AND
                 {{Quote("Direct")}} = 0 AND EXISTS (SELECT 1 FROM ({{RelationSql(source)}}) AS
                 {{Quote("candidate")}} WHERE {{match}} AND {{Quote("candidate")}}.{{Quote("Direct")}}
                 = 1)
                """,
                ScopeParameters(),
                affected =>
                {
                    if (affected < 0
                        || affected > role.Count)
                    {
                        throw new GraphQueryException(
                            GraphQueryFailureReason.SessionChanged,
                            "The native direct merge changed an impossible number of visited rows.");
                    }
                },
                cancellationToken)
            .ConfigureAwait(false);
    }

    internal override async ValueTask<long> CopyAsync(
        string source,
        string target,
        IReadOnlyList<string> columns,
        long count,
        CancellationToken cancellationToken
    )
    {
        _ = RequireRole(source);
        var role = RequireRole(target);
        _ = checked(role.Sequence + count);
        Session.Execution.Retain(count);
        _retained += count;
        var parameters = ScopeParameters();
        var position = _parameterPrefix + "base";
        parameters.Add(
            new MySqlGraphParameter(
                position,
                Metadata.FindProperty("Sequence")!.GetRelationalTypeMapping(),
                role.Sequence,
                false));

        var sequence = $$"""ROW_NUMBER() OVER (ORDER BY {{Quote("Sequence")}}) + @{{position}}""";
        var payload = CompleteColumns(columns);
        var values = PrefixValues(sequence)
            .Concat(columns.Select(Quote))
            .Concat(
                payload
                    .Skip(columns.Count)
                    .Select(column => column == "Direct"
                        ? Quote("Direct")
                        : "0"));

        await ExecuteExactAsync(
                $$"""
                INSERT INTO {{target}} ({{
                    string.Join(
                        ", ",
                        PrefixColumns()
                            .Concat(payload)
                            .Select(Quote))
                }}) SELECT {{string.Join(", ", values)}}
                 FROM ({{RelationSql(source)}}) AS {{Quote("copy")}}
                """,
                parameters,
                affected =>
                {
                    if (affected != count)
                    {
                        throw new GraphQueryException(
                            GraphQueryFailureReason.SessionChanged,
                            "The actual operation-result relation changed before native copy.");
                    }

                    role.Sequence = checked(role.Sequence + affected);
                    role.Count = checked(role.Count + affected);
                },
                cancellationToken)
            .ConfigureAwait(false);

        return count;
    }

    internal override async ValueTask ClearAsync(
        string table,
        long count,
        CancellationToken cancellationToken
    )
    {
        var role = RequireRole(table);
        await ExecuteExactAsync(
                $$"""DELETE FROM {{table}} WHERE {{ScopePredicate()}}""",
                ScopeParameters(),

                // WHY: The native affected-row count must match the expected effect.
                // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Local
                affected =>
                {
                    if (affected != count
                        || affected != role.Count)
                    {
                        throw new GraphQueryException(
                            GraphQueryFailureReason.SessionChanged,
                            "The actual operation-result ownership changed before native release.");
                    }

                    role.Count = 0;
                    role.Sequence = 0;
                    Session.Execution.Release(count);
                    _retained -= count;
                },
                cancellationToken)
            .ConfigureAwait(false);
    }

    private async ValueTask ClaimInstalledAsync(
        CancellationToken cancellationToken
    )
    {
        if (_ownerClaimed)
        {
            return;
        }

        var descriptor = Session.Descriptor.Workset;
        var owner = descriptor.Model.FindEntityType(descriptor.OwnerEntityName)!;
        await Session
            .RuntimeFacts
            .EnsureTransactionalAsync(
                Session,
                descriptor.InstalledResultEntities.Prepend(owner),
                cancellationToken)
            .ConfigureAwait(false);

        await MySqlGraphWorksetModelPolicy
            .ValidateInstalledResultSchemaAsync(Session, cancellationToken)
            .ConfigureAwait(false);

        _ownerAddress = Address(owner);
        Session.Execution.Retain(1);
        _ownerReserved = true;
        _ownerUncertain = true;
        var columns = s_ownerColumns
            .Concat(GraphColumns())
            .ToArray();

        var values = new[] { $$"""@{{_parameterPrefix}}op""" }.Concat(GraphValues());
        await ExecuteExactAsync(
                $$"""
                INSERT INTO {{_ownerAddress}} ({{string.Join(", ", columns.Select(Quote))}}) VALUES
                 ({{string.Join(", ", values)}})
                """,
                ScopeParameters(),

                // WHY: The native affected-row count must match the expected effect.
                // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Local
                affected =>
                {
                    if (affected != 1)
                    {
                        throw new InvalidOperationException("The installed result owner claim did not insert one row.");
                    }

                    _ownerClaimed = true;
                    _ownerUncertain = false;
                },
                cancellationToken)
            .ConfigureAwait(false);
    }

    private static string[] CompleteColumns(
        IReadOnlyList<string> selected
    ) => selected
        .Concat(
            s_completeColumns.Where(column => !selected.Contains(column)))

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    private IEnumerable<string> GraphColumns() => _graphParts.Select((_, index) =>
        "G" + index.ToString(CultureInfo.InvariantCulture));

    private IEnumerable<string> GraphValues() => _graphParts.Select((_, index) => $$"""
        @{{_parameterPrefix}}g{{
            index.ToString(CultureInfo.InvariantCulture)
        }}
        """);

    private IEnumerable<string> PrefixColumns() => (_installed
            ? s_installedPrefixColumns
            : s_transientPrefixColumns)
        .Concat(GraphColumns());

    private IEnumerable<string> PrefixValues(
        string sequence
    ) => (_installed
        ? new[] { $$"""@{{_parameterPrefix}}op""", sequence }
        : [sequence]).Concat(GraphValues());

    private string ScopePredicate() => $$"""
        {{
            (_installed
                ? $$"""{{Quote("OperationId")}} = @{{_parameterPrefix}}op"""
                : "1 = 1")
        }}{{
            string.Concat(
                GraphColumns()
                    .Select((column, index) => $$"""
                         AND {{Quote(column)}} = @{{_parameterPrefix}}g{{
                             index.ToString(CultureInfo.InvariantCulture)
                         }}
                        """))
        }}
        """;

    private List<MySqlGraphParameter> ScopeParameters()
    {
        List<MySqlGraphParameter> result = [];

        if (_installed)
        {
            var owner = Session.Descriptor.Workset.Model.FindEntityType(Session.Descriptor.Workset.OwnerEntityName)!;
            result.Add(
                new MySqlGraphParameter(
                    _parameterPrefix + "op",
                    owner.FindProperty("OperationId")!.GetRelationalTypeMapping(),
                    _operation,
                    false));
        }

        // WHY: ScopeParameters appends _graphParts entries directly in their existing traversal order.
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < _graphParts.Length; index++)
        {
            result.Add(
                new MySqlGraphParameter(
                    _parameterPrefix + "g" + index.ToString(CultureInfo.InvariantCulture),
                    _graphKey!.Components[index].NativeMapping!,
                    _graphParts[index],
                    false));
        }

        return result;
    }

    private Role RequireRole(
        string address
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        return _roles.TryGetValue(address, out var role)
            ? role
            : throw new InvalidOperationException("The result relation has no actual owned role at this address.");
    }

    private string Address(
        IEntityType entity
    ) => Session
        .Context
        .GetService<ISqlGenerationHelper>()
        .DelimitIdentifier(entity.GetTableName()!, entity.GetSchema());

    private async ValueTask ExecuteExactAsync(
        string sql,
        IReadOnlyList<MySqlGraphParameter>? parameters,
        Action<int> completed,
        CancellationToken cancellationToken
    )
    {
        await _context
            .ExecuteAsync(sql, parameters, completed, cancellationToken)
            .ConfigureAwait(false);

        RelationalDataReader? reader = null;
        Exception? failure = null;

        try
        {
            reader = await MySqlGraphCommand
                .ReadAsync(Session, "SHOW COUNT(*) WARNINGS", null, cancellationToken)
                .ConfigureAwait(false);

            if (!await reader
                    .DbDataReader
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false)
                || reader.DbDataReader.GetInt64(0) != 0)
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.QualificationUndetermined,
                    "A native operation-result transition has warnings or no exact warning proof.");
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await GraphReadCleanup
            .CaptureAsync(reader, failure)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(failure);
        _context.Validate(cancellationToken);
    }

    public override async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Exception? failure = null;

        // WHY: Required cleanup outlives forward cancellation. Every DELETE/DROP keeps
        // the Host/native per-command timeout, without another aggregate wallclock budget.
        try
        {
            if (_installed)
            {
                if (_ownerClaimed)
                {
                    foreach (var table in _roles.Keys.Reverse())
                    {
                        try
                        {
                            await _context
                                .ExecuteCleanupAsync(
                                    $$"""DELETE FROM {{table}} WHERE {{ScopePredicate()}}""",
                                    ScopeParameters(),
                                    CancellationToken.None)
                                .ConfigureAwait(false);
                        }
                        catch (Exception exception)
                        {
                            failure = failure is null
                                ? exception
                                : GraphReadCleanup.Combine(failure, exception);
                        }
                    }

                    try
                    {
                        var removed = await _context
                            .ExecuteCleanupAsync(
                                $$"""DELETE FROM {{_ownerAddress}} WHERE {{ScopePredicate()}}""",
                                ScopeParameters(),
                                CancellationToken.None)
                            .ConfigureAwait(false);

                        if (removed != 1)
                        {
                            throw new GraphQueryException(
                                GraphQueryFailureReason.CleanupRequiresHostAbort,
                                "The actual installed result owner changed before cleanup.");
                        }
                    }
                    catch (Exception exception)
                    {
                        failure = failure is null
                            ? exception
                            : GraphReadCleanup.Combine(failure, exception);
                    }
                }

                if (_ownerUncertain)
                {
                    var unknown = new GraphQueryException(
                        GraphQueryFailureReason.CleanupRequiresHostAbort,
                        "Installed result ownership is unknown; the Host must abort its work unit.");

                    failure = failure is null
                        ? unknown
                        : GraphReadCleanup.Combine(failure, unknown);
                }
            }
            else
            {
                try
                {
                    // WHY: Forward cancellation cannot abandon owned native scratch. The
                    // original Host command policy supplies each DROP's timeout.
                    await _workspace
                        .CleanupAsync(CancellationToken.None)
                        .ConfigureAwait(false);
                }
                catch (Exception exception)
                {
                    failure = exception;
                }
            }
        }
        finally
        {
            Session.Execution.Release(
                _retained
                + 1
                + (_ownerReserved
                    ? 1
                    : 0));

            _retained = 0;
            _ownerReserved = false;
        }

        if (failure is not null)
        {
            var state = new GraphQueryException(
                GraphQueryFailureReason.CleanupRequiresHostAbort,
                "Operation-result cleanup failed; the Host must abort the current work unit.")
            {
                Data =
                {
                    ["RequiresHostAbort"] = true,
                    ["RequiresSessionDiscard"] = !_installed
                        || Session.Connection.DbConnection.State is not ConnectionState.Open,
                },
            };

            throw new AggregateException(state, failure);
        }
    }

    private sealed class RootReceipts : ExpressionVisitor
    {
        private readonly HashSet<Expression> _roots;

        public RootReceipts(
            HashSet<Expression> roots
        )
        {
            _roots = roots;
        }

        protected override Expression VisitExtension(
            Expression node
        )
        {
            if (node is EntityQueryRootExpression)
            {
                _roots.Add(node);

                return node;
            }

            return base.VisitExtension(node);
        }
    }

    private sealed class Role
    {
        internal long Sequence { get; set; }
        internal long Count { get; set; }
    }

    /// <summary>Keeps simultaneous producers distinct while repeated execution shapes reuse native SQL.</summary>
    private sealed class ProducerSlots
    {
        private readonly Lock _gate = new();
        private int _next;

        internal int Claim()
        {
            lock (_gate)
            {
                var slot = _next;
                _next = checked(slot + 1);

                return slot;
            }
        }
    }
}
