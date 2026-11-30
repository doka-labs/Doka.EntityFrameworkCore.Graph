namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Owns finite database result/frontier rows in one qualified native session.</summary>
/// <remarks>All de-duplication and exclusion use the copied native coordinate domains.</remarks>
internal sealed class GraphRelationalSetTable : GraphRelationalSetStorage
{
    private static readonly string[] s_resultColumns = ["Direct", "Kind", "EffectOperation", "EffectKind"];
    private static readonly string[] s_installedPrefixColumns = ["OperationId", "Sequence"];
    private static readonly string[] s_temporaryPrefixColumns = ["Sequence"];

    private readonly GraphBinding _binding;
    private readonly GraphRelationalWorkspaceDialect _dialect;
    private readonly GraphExecutionScope _execution;

    private readonly GraphKeyDescriptor? _graphKey;

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private readonly object?[] _graphParts;
    private readonly HashSet<Expression> _knownRoots = new(ReferenceEqualityComparer.Instance);
    private readonly Guid _operation = Guid.NewGuid();
    private readonly string _parameterPrefix;
    private readonly Dictionary<string, Role> _roles = new(StringComparer.Ordinal);
    private readonly GraphRelationalReadSession _session;
    private readonly ISqlGenerationHelper _sql;
    private bool _disposed;
    private bool _ownerClaimed;
    private bool _ownerUncertain;
    private bool _published;
    private long _retained;

    internal GraphRelationalSetTable(
        GraphBinding binding,
        GraphInstanceKey graph,
        GraphRelationalReadSession session,
        GraphExecutionScope execution,
        GraphRelationalWorkspaceDialect dialect
    )
    {
        _binding = binding;
        _session = session;
        _execution = execution;
        _dialect = dialect;
        _parameterPrefix = "r" + _operation.ToString("N") + "_";
        _sql = session.Context.GetService<ISqlGenerationHelper>();
        Metadata = binding.Descriptor.Workset.RequireResult(binding.Descriptor);
        _graphKey = binding.Descriptor.Sources.FirstOrDefault(source => source.GraphKey is not null)
            ?.GraphKey;

        _graphParts = _graphKey is null
            ? []
            : GraphRelationalProjection.Split(_graphKey, graph);

        execution.Retain(1);
    }

    internal override IEntityType Metadata { get; }
    internal override IReadOnlySet<Expression> KnownRoots => _knownRoots;

    private bool Installed => _binding.Descriptor.Workset.IsInstalled;
    internal override void Publish() => _published = true;

    internal override string Quote(
        string name
    ) => _sql.DelimitIdentifier(name);

    /// <inheritdoc />
    internal override async ValueTask<string> CreateLookupAsync(
        IReadOnlyList<IReadOnlyList<string>> tuples,
        CancellationToken cancellationToken
    )
    {
        var address = await CreateAsync(cancellationToken)
            .ConfigureAwait(false);

        var eligible = new bool[tuples.Count];

        for (var index = 0; index < tuples.Count; index++)
        {
            var tuple = tuples[index];
            List<GraphNativeValueFacts> facts = [];

            // WHY: Qualify each indexed tuple column in order before the native index budget is evaluated.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var columnIndex = 0; columnIndex < tuple.Count; columnIndex++)
            {
                var column = tuple[columnIndex];
                var property = Metadata.FindProperty(column)
                    ?? throw new InvalidOperationException("A result lookup requires its complete existing tuple.");

                var native = !Installed && Coordinate(column) is { } component
                    ? await _session
                        .QualifyWorkspaceCoordinateAsync(
                            _binding.Descriptor,
                            component,
                            cancellationToken,
                            property)
                        .ConfigureAwait(false)
                    : GraphRelationalResultLookupLayout.Value(
                        property.GetRelationalTypeMapping(),
                        null,
                        property.GetMaxLength());

                facts.Add(native with { MaxLength = native.MaxLength ?? property.GetMaxLength() });
            }

            eligible[index] = _dialect.CanIndexLookup(facts, _session);

            if (!eligible[index])
            {
                // WHY: Optional access paths never truncate or reject a complete native equality domain.
                Require(address)
                    .UnindexedLookups
                    .Add(
                        $$""" /* unindexed reference lookup: {{string.Join(",", tuple)}} */""");
            }
        }

        if (!Installed)
        {
            foreach (var index in GraphResultLookupLayout.Covers(tuples, eligible))
            {
                var name = Quote(
                    "dg_lk_"
                    + Guid
                        .NewGuid()
                        .ToString("N"));

                await ExecuteAsync(
                        _dialect.CreateLookupIndexSql(
                            address,
                            name,
                            string.Join(
                                ", ",
                                tuples[index]
                                    .Select(Quote))),
                        [],
                        null,
                        cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        return address;
    }

    /// <summary>Claims a fresh finite role before publishing any query root that can consume it.</summary>
    internal override async ValueTask<string> CreateAsync(
        CancellationToken cancellationToken
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _session.Validate(_execution, cancellationToken);
        string address;

        if (Installed)
        {
            await ClaimOwnerAsync(cancellationToken)
                .ConfigureAwait(false);

            if (_roles.Count >= GraphWorksetDescriptor.ResultRoles.Count)
            {
                throw new InvalidOperationException("The finite result-role inventory is exhausted.");
            }

            var entity = _binding.Descriptor.Workset.Model.FindEntityType(
                _binding.Descriptor.Workset.ResultStorageEntityName(GraphWorksetDescriptor.ResultRoles[_roles.Count]))!;

            GraphRelationalResultLookupLayout.Require(entity, _binding.Descriptor, _roles.Count, _dialect);
            await _session
                .RequireReadViewAsync([entity], cancellationToken)
                .ConfigureAwait(false);

            foreach (var property in Metadata.GetProperties())
            {
                if (Coordinate(property.Name) is { } component)
                {
                    await _session
                        .QualifyWorkspaceCoordinateAsync(
                            _binding.Descriptor,
                            component,
                            cancellationToken,
                            entity.FindProperty(property.Name)!)
                        .ConfigureAwait(false);
                }
            }

            await _dialect
                .RequireLookupIndexesAsync(_session, entity, cancellationToken)
                .ConfigureAwait(false);

            address = _sql.DelimitIdentifier(entity.GetTableName()!, entity.GetSchema());
        }
        else
        {
            List<string> fields = [];

            foreach (var property in Metadata.GetProperties())
            {
                var native = Coordinate(property.Name) is { } component
                    ? await _session
                        .QualifyWorkspaceCoordinateAsync(
                            _binding.Descriptor,
                            component,
                            cancellationToken,
                            property)
                        .ConfigureAwait(false)
                    : null;

                var field = $$"""
                    {{Quote(property.Name)}} {{
                        native?.ColumnType
                        ?? property.GetRelationalTypeMapping()
                            .StoreType
                    }}
                    """;

                if (native is not null)
                {
                    field += _dialect.CollationSql(native, _sql);
                }

                field += true switch
                {
                    _ when property.Name == "Sequence" => " NOT NULL PRIMARY KEY",
                    _ when property.IsNullable => " NULL",
                    _ => " NOT NULL",
                };

                fields.Add(field);
            }

            address = Quote(
                _dialect.TemporaryName(
                    "dg_"
                    + Guid
                        .NewGuid()
                        .ToString("N")));

            await ExecuteAsync(
                    _dialect.CreateTemporaryTableSql(address, string.Join(", ", fields)),
                    [],
                    _ =>
                    {
                        _roles.Add(
                            address,
                            new Role
                            {
                                Creation = GraphRelationalTemporaryCreation.Capture(_session),
                            });
                    },
                    cancellationToken)
                .ConfigureAwait(false);
        }

        if (Installed)
        {
            _roles.Add(address, new Role());
        }

        return address;
    }

    internal override string RelationSql(
        string address
    )
    {
        var role = Require(address);

        return $$"""
            SELECT {{string.Join(", ", Metadata.GetProperties().Select(property => Quote(property.Name)))}}
            FROM {{address}}
            WHERE {{ScopePredicate()}}{{string.Concat(role.UnindexedLookups)}}
            """;
    }

    internal override IQueryable<Dictionary<string, object>> Root(
        string address
    ) => RootSql(RelationSql(address));

    internal override IQueryable<Dictionary<string, object>> RootSql(
        string sql
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _session.Validate(_execution, CancellationToken.None);
        using var command = _session
            .Context
            .Database
            .GetDbConnection()
            .CreateCommand();

        var parameters = ScopeParameters()
            .Select(parameter => parameter.Create(command))
            .Cast<object>()
            .ToArray();

        var query = _session
            .Context
            .Set<Dictionary<string, object>>(Metadata.Name)
            .FromSqlRaw(sql, parameters)
            .AsNoTracking();

        if (_published)
        {
            new RootReceipts(_knownRoots).Visit(query.Expression);
        }

        return query;
    }

    // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them as
    // object.
    /// <summary>Stages a bounded charged projection; native domains govern later distinct.</summary>
    internal override async ValueTask AppendAsync(
        string address,
        IReadOnlyList<string> columns,
        IReadOnlyList<object?[]> rows,
        CancellationToken cancellationToken
    )
    {
        Require(address);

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
            throw new InvalidOperationException("A result batch must match its actual finite payload columns.");
        }

        _session.Validate(_execution, cancellationToken);
        var payload = CompleteColumns(columns);
        var limit = _dialect.MaximumParameters(_session);
        var scopeCount = ScopeParameters()
            .Count;

        var maximumRows = limit > scopeCount
            ? (limit - scopeCount) / (payload.Length + 1)
            : 0;

        if (maximumRows <= 0)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.UnsupportedCombination,
                "One complete native result row exceeds the qualified workspace parameter capacity.");
        }

        for (var offset = 0; offset < rows.Count;)
        {
            var count = Math.Min(maximumRows, rows.Count - offset);
            await AppendChunkAsync(
                    address,
                    columns,
                    payload,
                    rows,
                    offset,
                    count,
                    cancellationToken)
                .ConfigureAwait(false);

            offset += count;
        }
    }

    // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them as
    // object.
    /// <summary>Preserves exact row attribution while respecting the actual native command parameter limit.</summary>
    private async ValueTask AppendChunkAsync(
        string address,
        IReadOnlyList<string> columns,
        string[] payload,
        IReadOnlyList<object?[]> rows,
        int offset,
        int count,
        CancellationToken cancellationToken
    )
    {
        var role = Require(address);
        _execution.Retain(count);
        _retained = checked(_retained + count);
        var parameters = ScopeParameters();
        var names = PrefixColumns()
            .Concat(payload)
            .ToArray();

        var values = new string[count];
        var before = role.Sequence;
        _ = checked(before + count);
        var properties = new IProperty[payload.Length];
        var uniformNames = new string?[payload.Length];

        for (var component = 0; component < payload.Length; component++)
        {
            var property = Metadata.FindProperty(payload[component])!;
            properties[component] = property;
            object? uniform;
            bool reusable;

            if (component < columns.Count)
            {
                reusable = GraphUniformBatchColumn.TryGet(
                    property.GetRelationalTypeMapping(),
                    rows,
                    offset,
                    count,
                    component,
                    out uniform);
            }
            else
            {
                uniform = DefaultValue(property);
                reusable = GraphUniformBatchColumn.CanReuseValue(property.GetRelationalTypeMapping(), uniform);
            }

            if (reusable)
            {
                // WHY: Reuse stays inside this one typed column and command chunk. Each
                // resulting parameter still follows the complete native binding/validation path.
                var name = "u" + component.ToString(CultureInfo.InvariantCulture);
                parameters.Add(Parameter(name, property.Name, uniform));
                uniformNames[component] = $$"""@{{_parameterPrefix}}{{name}}""";
            }
        }

        for (var index = 0; index < count; index++)
        {
            var sequence = "s" + index.ToString(CultureInfo.InvariantCulture);
            parameters.Add(Parameter(sequence, "Sequence", checked(before + index + 1)));
            var tuple = PrefixValues($$"""@{{_parameterPrefix}}{{sequence}}""")
                .ToList();

            for (var component = 0; component < payload.Length; component++)
            {
                if (uniformNames[component] is { } uniformName)
                {
                    tuple.Add(uniformName);

                    continue;
                }

                var name = "v"
                    + index.ToString(CultureInfo.InvariantCulture)
                    + "c"
                    + component.ToString(CultureInfo.InvariantCulture);

                tuple.Add($$"""@{{_parameterPrefix}}{{name}}""");
                var property = properties[component];
                var value = component < columns.Count
                    ? rows[offset + index][component]
                    : DefaultValue(property);

                parameters.Add(Parameter(name, property.Name, value));
            }

            values[index] = $$"""({{string.Join(", ", tuple)}})""";
        }

        await ExecuteAsync(
                $$"""
                INSERT INTO {{address}} ({{string.Join(", ", names.Select(Quote))}})
                VALUES {{string.Join(", ", values)}}
                """,
                parameters,
                affected =>
                {
                    if (affected != count)
                    {
                        throw new GraphQueryException(
                            GraphQueryFailureReason.QualificationUndetermined,
                            "The native result append did not preserve its exact cardinality.");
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

    /// <summary>Builds a unique native frontier and optionally excludes already discovered native tuples.</summary>
    internal override async ValueTask<long> CompactAsync(
        string source,
        string target,
        IReadOnlyList<string> identity,
        long maximum,
        CancellationToken cancellationToken,
        string? except = null,
        bool limitOrigins = false
    )
    {
        Require(source);
        var role = Require(target);
        _execution.Retain(maximum);
        _retained = checked(_retained + maximum);
        var parameters = ScopeParameters();
        parameters.Add(Parameter("base", "Sequence", role.Sequence));
        var keys = identity
            .Select(name => $$"""{{Quote("candidate")}}.{{Quote(name)}}""")
            .ToArray();

        var keySql = string.Join(", ", keys);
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

        var payload = CompleteColumns(identity);
        var sequence = $$"""ROW_NUMBER() OVER (ORDER BY {{keySql}}) + @{{_parameterPrefix}}base""";
        var selected = PrefixValues(sequence)
            .Concat(keys)
            .Concat(
                payload
                    .Skip(identity.Count)
                    .Select(column => column switch
                    {
                        "Direct" => originLimited switch
                        {
                            true => $$"""{{Quote("candidate")}}.{{Quote("Direct")}}""",
                            _ => $$"""MAX({{Quote("candidate")}}.{{Quote("Direct")}})""",
                        },
                        _ => "0",
                    }));

        long added = 0;
        await ExecuteChangedAsync(
                $$"""
                INSERT INTO {{target}}
                ({{string.Join(", ", PrefixColumns().Concat(payload).Select(Quote))}}) SELECT
                {{string.Join(", ", selected)}}
                FROM {{from}}{{excluded}}{{
                    (originLimited
                        ? ""
                        : $$""" GROUP BY {{keySql}}""")
                }}
                """,
                parameters,
                new GraphRelationalWorkspacePopulation(target, ScopePredicate(), maximum, role.Count, true),
                affected =>
                {
                    if (affected < 0
                        || affected > maximum)
                    {
                        throw new GraphQueryException(
                            GraphQueryFailureReason.QualificationUndetermined,
                            "The native distinct returned an impossible result count.");
                    }

                    added = affected;
                    role.Count = checked(role.Count + added);
                    role.Sequence = checked(role.Sequence + added);
                    _execution.Release(maximum - added);
                    _retained -= maximum - added;
                },
                cancellationToken)
            .ConfigureAwait(false);

        return added;
    }

    /// <inheritdoc />
    internal override async ValueTask MergeDirectAsync(
        string source,
        string target,
        IReadOnlyList<string> identity,
        CancellationToken cancellationToken
    )
    {
        var candidates = Require(source);
        var role = Require(target);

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

        var predicate = $$"""
            {{ScopePredicate()}} AND {{Quote("Direct")}} = 0
            AND EXISTS (SELECT 1
            FROM ({{RelationSql(source)}}) AS {{Quote("candidate")}}
            WHERE {{match}}
            AND {{Quote("candidate")}}.{{Quote("Direct")}} = 1)
            """;

        await ExecuteChangedAsync(
                $$"""UPDATE {{target}} SET {{Quote("Direct")}} = 1 WHERE {{predicate}}""",
                ScopeParameters(),
                new GraphRelationalWorkspacePopulation(target, predicate, role.Count, null, false),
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
        Require(source);
        var role = Require(target);
        _execution.Retain(count);
        _retained = checked(_retained + count);
        var parameters = ScopeParameters();
        parameters.Add(Parameter("base", "Sequence", role.Sequence));
        var payload = CompleteColumns(columns);
        var sequence = $$"""
            ROW_NUMBER() OVER (ORDER BY {{Quote("Sequence")}}) + @{{_parameterPrefix}}base
            """;

        var values = PrefixValues(sequence)
            .Concat(columns.Select(Quote))
            .Concat(
                payload
                    .Skip(columns.Count)
                    .Select(column => column == "Direct"
                        ? Quote("Direct")
                        : "0"));

        await ExecuteChangedAsync(
                $$"""
                INSERT INTO {{target}}
                ({{string.Join(", ", PrefixColumns().Concat(payload).Select(Quote))}}) SELECT
                {{string.Join(", ", values)}}
                FROM ({{RelationSql(source)}}) AS {{Quote("copy")}}
                """,
                parameters,
                new GraphRelationalWorkspacePopulation(target, ScopePredicate(), count, role.Count, true),
                affected =>
                {
                    if (affected != count)
                    {
                        throw new GraphQueryException(
                            GraphQueryFailureReason.SessionChanged,
                            "The owned result frontier changed before its native copy.");
                    }

                    role.Count = checked(role.Count + affected);
                    role.Sequence = checked(role.Sequence + affected);
                },
                cancellationToken)
            .ConfigureAwait(false);

        return count;
    }

    internal override async ValueTask ClearAsync(
        string address,
        long count,
        CancellationToken cancellationToken
    )
    {
        var role = Require(address);
        var predicate = ScopePredicate();
        await ExecuteChangedAsync(
                $$"""DELETE FROM {{address}} WHERE {{predicate}}""",
                ScopeParameters(),
                new GraphRelationalWorkspacePopulation(address, predicate, count, role.Count, false),

                // WHY: The native affected-row count must match the expected effect.
                // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Local
                affected =>
                {
                    if (affected != count
                        || affected != role.Count)
                    {
                        throw new GraphQueryException(
                            GraphQueryFailureReason.SessionChanged,
                            "The actual result-role ownership changed before release.");
                    }

                    role.Count = 0;
                    role.Sequence = 0;
                    _execution.Release(count);
                    _retained -= count;
                },
                cancellationToken)
            .ConfigureAwait(false);
    }

    private async ValueTask ClaimOwnerAsync(
        CancellationToken cancellationToken
    )
    {
        if (_ownerClaimed)
        {
            return;
        }

        var descriptor = _binding.Descriptor.Workset;
        var owner = descriptor.Model.FindEntityType(descriptor.OwnerEntityName)!;
        await _session
            .RequireReadViewAsync([owner], cancellationToken)
            .ConfigureAwait(false);

        var address = _sql.DelimitIdentifier(owner.GetTableName()!, owner.GetSchema());
        var columns = GraphColumns()
            .Prepend("OperationId");

        var values = new[] { $$"""@{{_parameterPrefix}}op""" }.Concat(GraphValues());
        _ownerUncertain = true;
        await ExecuteAsync(
                $$"""
                INSERT INTO {{address}} ({{string.Join(", ", columns.Select(Quote))}})
                VALUES ({{string.Join(", ", values)}})
                """,
                ScopeParameters(),

                // WHY: The native affected-row count must match the expected effect.
                // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Local
                affected =>
                {
                    if (affected != 1)
                    {
                        throw new InvalidOperationException(
                            "The installed result owner did not claim exactly one row.");
                    }

                    _ownerClaimed = true;
                    _ownerUncertain = false;
                },
                cancellationToken)
            .ConfigureAwait(false);
    }

    private static string[] CompleteColumns(
        IReadOnlyList<string> columns
    ) => columns
        .Concat(
            s_resultColumns.Where(column => !columns.Contains(column)))

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    private GraphKeyComponentDescriptor? Coordinate(
        string name
    )
    {
        if (name.Length < 2
            || !int.TryParse(name.AsSpan(1), out var index))
        {
            return null;
        }

        var key = name[0] switch
        {
            'G' => _graphKey,
            'E' => _binding.Descriptor.Sources.First(source => source.Kind is GraphSourceKind.Edge)
                .Key,
            _ => _binding.Descriptor.Sources.First(source => source.Kind is GraphSourceKind.Node
                    or GraphSourceKind.HostNode)
                .Key,
        };

        return key!.Components[index];
    }

    private IEnumerable<string> GraphColumns() => _graphParts.Select((_, index) =>
        "G" + index.ToString(CultureInfo.InvariantCulture));

    private IEnumerable<string> GraphValues() => _graphParts.Select((_, index) =>
        $$"""@{{_parameterPrefix}}g{{index.ToString(CultureInfo.InvariantCulture)}}""");

    private IEnumerable<string> PrefixColumns() => (Installed
            ? s_installedPrefixColumns
            : s_temporaryPrefixColumns)
        .Concat(GraphColumns());

    private IEnumerable<string> PrefixValues(
        string sequence
    ) => (Installed
        ? new[] { $$"""@{{_parameterPrefix}}op""", sequence }
        : [sequence]).Concat(GraphValues());

    private string ScopePredicate() => $$"""
        {{
            (Installed
                ? $$"""{{Quote("OperationId")}} = @{{_parameterPrefix}}op"""
                : "1 = 1")
        }}{{
            string.Concat(
                GraphColumns()
                    .Select((column, index) => $$"""
                         AND {{Quote(column)}} =
                        @{{_parameterPrefix}}g{{index.ToString(CultureInfo.InvariantCulture)}}
                        """))
        }}
        """;

    private List<GraphRelationalWorkspaceParameter> ScopeParameters()
    {
        List<GraphRelationalWorkspaceParameter> result = [];

        if (Installed)
        {
            var owner = _binding.Descriptor.Workset.Model.FindEntityType(_binding.Descriptor.Workset.OwnerEntityName)!;
            result.Add(
                new GraphRelationalWorkspaceParameter(
                    _parameterPrefix + "op",
                    owner.FindProperty("OperationId")!.GetRelationalTypeMapping(),
                    _operation,
                    false));
        }

        // WHY: Pair each graph component with SQL parameter and column names derived from its exact position.
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < _graphParts.Length; index++)
        {
            result.Add(
                Parameter(
                    "g" + index.ToString(CultureInfo.InvariantCulture),
                    "G" + index.ToString(CultureInfo.InvariantCulture),
                    _graphParts[index]));
        }

        return result;
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private GraphRelationalWorkspaceParameter Parameter(
        string name,
        string property,
        object? value
    )
    {
        var mapped = Metadata.FindProperty(property)!;

        return new GraphRelationalWorkspaceParameter(
            _parameterPrefix + name,
            mapped.GetRelationalTypeMapping(),
            value,
            mapped.IsNullable);
    }

    private Role Require(
        string address
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        return _roles.TryGetValue(address, out var role)
            ? role
            : throw new InvalidOperationException("The temporary result role was not created by this owner.");
    }

    private ValueTask ExecuteAsync(
        string text,
        IReadOnlyList<GraphRelationalWorkspaceParameter> parameters,
        Action<long>? completed,
        CancellationToken cancellationToken,
        bool cleanup = false
    ) => GraphRelationalWorkspaceCommand.ExecuteAsync(
        _session,
        _execution,
        text,
        parameters,
        completed,
        cancellationToken,
        cleanup);

    private ValueTask ExecuteChangedAsync(
        string text,
        IReadOnlyList<GraphRelationalWorkspaceParameter> parameters,
        GraphRelationalWorkspacePopulation population,
        Action<long>? completed,
        CancellationToken cancellationToken,
        bool cleanup = false
    ) => GraphRelationalWorkspaceCommand.ExecuteOwnedAsync(
        _session,
        _execution,
        _dialect,
        _sql,
        text,
        parameters,
        population,
        completed,
        cancellationToken,
        cleanup);

    /// <inheritdoc />
    public override async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        Exception? failure = null;

        // WHY: Release acknowledged ownership after forward cancellation, using only the
        // Host/native per-command timeout rather than a hidden aggregate cleanup deadline.
        var cleanupCancellationToken = CancellationToken.None;

        foreach (var role in _roles.Reverse())
        {
            try
            {
                var state = role.Value;

                if (!Installed
                    && state.Creation.WasRolledBack(_session, _dialect))
                {
                    // WHY: Only successful rollback of the same actual marker proves that this
                    // native transactional CREATE disappeared. Objects created before it still need DROP.
                    _session.ValidateCleanup(cleanupCancellationToken);

                    continue;
                }

                if (Installed)
                {
                    var predicate = ScopePredicate();
                    await ExecuteChangedAsync(
                            $$"""DELETE FROM {{role.Key}} WHERE {{predicate}}""",
                            ScopeParameters(),
                            new GraphRelationalWorkspacePopulation(role.Key, predicate, state.Count, null, false),
                            null,
                            cleanupCancellationToken,
                            cleanup: true)
                        .ConfigureAwait(false);
                }
                else
                {
                    await ExecuteAsync(
                            _dialect.DropTemporaryTableSql(role.Key),
                            ScopeParameters(),
                            null,
                            cleanupCancellationToken,
                            cleanup: true)
                        .ConfigureAwait(false);
                }
            }
            catch (Exception error)
            {
                failure = failure is null
                    ? error
                    : new AggregateException(failure, error);
            }
        }

        if (Installed && (_ownerClaimed || _ownerUncertain))
        {
            try
            {
                var owner = _binding.Descriptor.Workset.Model.FindEntityType(
                    _binding.Descriptor.Workset.OwnerEntityName)!;

                var address = _sql.DelimitIdentifier(owner.GetTableName()!, owner.GetSchema());
                await ExecuteAsync(
                        $$"""DELETE FROM {{address}} WHERE {{ScopePredicate()}}""",
                        ScopeParameters(),
                        null,
                        cleanupCancellationToken,
                        cleanup: true)
                    .ConfigureAwait(false);
            }
            catch (Exception error)
            {
                failure = failure is null
                    ? error
                    : new AggregateException(failure, error);
            }
        }

        _disposed = true;
        _roles.Clear();
        _knownRoots.Clear();
        failure = GraphReadCleanup.Release(_execution, _retained + 1, failure);
        _retained = 0;
        GraphReadCleanup.Throw(failure);
    }

    private sealed class Role
    {
        internal long Count;
        internal GraphRelationalTemporaryCreation Creation;
        internal long Sequence;
        internal List<string> UnindexedLookups { get; } = [];
    }

    private sealed class RootReceipts : ExpressionVisitor
    {
        private readonly HashSet<Expression> _receipts;

        public RootReceipts(
            HashSet<Expression> receipts
        )
        {
            _receipts = receipts;
        }

        protected override Expression VisitExtension(
            Expression node
        )
        {
            if (node is EntityQueryRootExpression)
            {
                _receipts.Add(node);

                return node;
            }

            return base.VisitExtension(node);
        }
    }
}
