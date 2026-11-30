namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
// exchange them as object.
/// <summary>Contains a bounded scalar workset projection; it never materializes a host or property-bag row.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed record MySqlGraphWorksetNodeRow(
    object?[] Components,
    long Sequence
);

// WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
// exchange them as object.
/// <summary>Retains a native candidate address together with the actual Current anchor.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed record MySqlGraphWorksetCandidate(
    long Sequence,
    object?[] Locator
);

// WHY: EF Core supports only Dictionary<string, object> as a property-bag entity type, so these rows keep
// that type.
// https://learn.microsoft.com/ef/core/modeling/shadow-properties#property-bag-entity-types
/// <summary>Keeps expression composition typed without materializing either join-side entity.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed record MySqlGraphWorksetJoin<TOriginal>(
    Dictionary<string, object> Current,
    TOriginal Original
);

// WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
// exchange them as object.
/// <summary>Combines only scalar anchor components and the existing native admission projection.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed record MySqlGraphWorksetEdgeRow<TNodeKey>(
    object?[] Anchor,
    MySqlGraphEdgeRow<TNodeKey> Edge
)
    where TNodeKey : notnull;

// WHY: This type exchanges mapped column values, which carry the CLR types of different EF Core properties; EF Core and
// ADO.NET accept them only as object.
/// <summary>Shares the concrete typed row protocol between the two native workspace lifetimes.</summary>
internal abstract partial class MySqlGraphWorkset<TNodeKey> : GraphWorkset<TNodeKey>
    where TNodeKey : notnull
{
    // WHY: Immutable constant data; each closed generic type holding its own copy shares no state.
    // ReSharper disable once StaticMemberInGenericType
    private static readonly string[] s_prefixColumns = ["OperationId", "Sequence"];

    private static readonly ConditionalWeakTable<GraphKeyDescriptor, Lazy<Func<object?[], TNodeKey>>> s_composers =
        new();

    private readonly Func<object?[], TNodeKey> _compose;
    private readonly GraphKeyDescriptor? _graphKey;
    private readonly object?[] _graphParts;
    private readonly IEntityType _row;
    private long _continuation;
    private long _currentCount;
    private bool _currentExhausted;
    private bool _disposed;
    private bool _failed;
    private long _nextCount;
    private long _pendingUnits;
    private bool _portionActive;
    private long _roundEnd;
    private long _sequence;
    private long _visitedCount;

    protected MySqlGraphWorkset(
        MySqlGraphSession session,
        GraphInstanceKey graphKey,
        Guid operationId,
        string visited,
        string current,
        string next,
        GraphWorksetIdentityLayout layout,
        bool discoveryRounds = false
    )
    {
        MySqlGraphWorksetModelPolicy.Validate(session);
        Session = session;
        Storage = MySqlGraphWorksetContext.ForQuery(session);
        OperationId = operationId;
        Layout = layout;
        DiscoveryRounds = discoveryRounds;
        VisitedTable = visited;
        CurrentTable = discoveryRounds
            ? visited
            : current;

        NextTable = discoveryRounds
            ? visited
            : next;

        Key = MySqlGraphWorksetModelPolicy.NodeKey(session.Descriptor);
        _graphKey = MySqlGraphWorksetModelPolicy.GraphKey(session.Descriptor);
        _row = session.Descriptor.Workset.Model.FindEntityType(session.Descriptor.Workset.NodeEntityName)!;
        session.Execution.Retain(1);

        try
        {
            _graphParts = _graphKey is null
                ? []
                : graphKey.Split(_graphKey);

            _compose = s_composers.GetValue(
                    Key,
                    static key =>
                        new Lazy<Func<object?[], TNodeKey>>(
                            () => CreateComposer(key),
                            LazyThreadSafetyMode.ExecutionAndPublication))
                .Value;
        }
        catch
        {
            session.Execution.Release(1);

            throw;
        }
    }

    internal MySqlGraphSession Session { get; }
    protected MySqlGraphWorksetContext Storage { get; }
    internal Guid OperationId { get; }
    internal GraphKeyDescriptor Key { get; }
    internal string VisitedTable { get; }
    internal string CurrentTable { get; private set; }
    internal string NextTable { get; private set; }
    internal bool RequiresHostAbort { get; private set; }
    internal bool RequiresSessionDiscard { get; private set; }
    protected abstract bool Temporary { get; }

    /// <summary>Retains physical identity independently of the complete stored scope and node values.</summary>
    protected GraphWorksetIdentityLayout Layout { get; }

    /// <summary>Gets whether complete native node identity keys admit candidates without rowwise proofs.</summary>
    protected bool IdentityKeyed => Layout.IdentityKeyed;

    /// <summary>Gets whether frontier roles alias one native canonical identity relation.</summary>
    private bool DiscoveryRounds { get; }

    internal override async ValueTask SeedAsync(
        TNodeKey key,
        CancellationToken cancellationToken
    )
    {
        EnsureLive(cancellationToken);

        if (_visitedCount != 0)
        {
            throw new InvalidOperationException("A workset may be seeded only once.");
        }

        if (DiscoveryRounds)
        {
            await AddDiscoveryBatchAsync(new[] { key }, cancellationToken)
                .ConfigureAwait(false);

            _currentCount = 1;
            _nextCount = 0;
            _roundEnd = _sequence;

            return;
        }

        await InsertSeedAsync(key, cancellationToken)
            .ConfigureAwait(false);
    }

    internal override async ValueTask<long> AddNextBatchAsync(
        ReadOnlyMemory<TNodeKey> keys,
        CancellationToken cancellationToken
    )
    {
        EnsureLive(cancellationToken);
        if (DiscoveryRounds)
        {
            return await AddDiscoveryBatchAsync(keys, cancellationToken)
                .ConfigureAwait(false);
        }

        long total = 0;

        for (var offset = 0; offset < keys.Length;)
        {
            var capacity = Math.Min(128, keys.Length - offset);

            if (Session.Execution.RemainingRetainedRecords is { } remaining)
            {
                var available = (int)Math.Min(capacity, Math.Max(0, (remaining - 1) / 2));

                if (available == 0)
                {
                    if (!await AlreadyVisitedAsync(keys.Slice(offset, capacity), cancellationToken)
                        .ConfigureAwait(false))
                    {
                        throw Session.Execution.CreateBudgetExceededException(GraphBudgetKind.RetainedSearchStates);
                    }

                    offset += capacity;

                    continue;
                }

                capacity = available;
            }

            var batch = keys.Slice(offset, capacity);
            total = checked(total
                + await AddBatchAsync(batch, cancellationToken)
                    .ConfigureAwait(false));

            offset += capacity;
        }

        return total;
    }

    internal override async ValueTask<GraphWorksetPortion<TNodeKey>?> ReadCurrentAsync(
        int maximum,
        CancellationToken cancellationToken
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximum);
        EnsureLive(cancellationToken);

        if (_portionActive)
        {
            throw new InvalidOperationException("The current workset portion must finish before advancing.");
        }

        var after = _continuation;
        var until = DiscoveryRounds
            ? _roundEnd
            : long.MaxValue;

        var root = Root(CurrentTable)
            .Where(row => EF.Property<long>(row, "Sequence") > after
                && EF.Property<long>(row, "Sequence") <= until)
            .OrderBy(row => EF.Property<long>(row, "Sequence"));

        var rowParameter = Expression.Parameter(typeof(Dictionary<string, object>), "frontier");
        var components = Expression.NewArrayInit(
            typeof(object),
            Key.Components.Select((_, index) =>
                Expression.Convert(
                    MySqlGraphProjection.Property(
                        rowParameter,
                        _row.FindProperty("K" + index.ToString(CultureInfo.InvariantCulture))!),
                    typeof(object))));

        var projected = Expression.New(
            typeof(MySqlGraphWorksetNodeRow)
                .GetConstructors()
                .Single(),
            components,
            MySqlGraphProjection.Property(rowParameter, _row.FindProperty("Sequence")!));

        var query = MySqlGraphSourceQuery.Select<MySqlGraphWorksetNodeRow>(
            root,
            Expression.Lambda(projected, rowParameter));

        var capacity = maximum;

        if (Session.Execution.RemainingRetainedRecords is { } remaining)
        {
            // WHY: Raw scalar rows and the completed canonical portion overlap until its reader is closed.
            capacity = (int)Math.Min(capacity, Math.Max(0, (remaining - 2) / 2));
        }

        if (capacity == 0)
        {
            var exists = await query
                .AnyAsync(cancellationToken)
                .ConfigureAwait(false);

            Session.Validate(cancellationToken);

            if (exists)
            {
                throw Session.Execution.CreateBudgetExceededException(GraphBudgetKind.RetainedSearchStates);
            }

            _currentExhausted = true;

            return null;
        }

        using var rows = await MySqlGraphRows<MySqlGraphWorksetNodeRow>
            .ReadAsync(
                query,
                Session.Execution,
                capacity,
                cancellationToken)
            .ConfigureAwait(false);

        Session.Validate(cancellationToken);

        if (rows is null
            || rows.Count == 0)
        {
            _currentExhausted = true;

            return null;
        }

        Session.Execution.Retain((long)rows.Count + 1);

        try
        {
            var nodes = new TNodeKey[rows.Count];

            for (var index = 0; index < nodes.Length; index++)
            {
                nodes[index] = _compose(rows[index].Components);
            }

            var first = rows[0].Sequence;
            var last = rows[^1].Sequence;
            var portion = new GraphWorksetPortion<TNodeKey>(
                nodes,
                first,
                last,
                () =>
                {
                    Array.Clear(nodes);
                    Session.Execution.Release((long)nodes.Length + 1);
                    _portionActive = false;
                });

            _portionActive = true;
            _continuation = last;

            return portion;
        }
        catch
        {
            Session.Execution.Release((long)rows.Count + 1);

            throw;
        }
    }

    internal override async ValueTask<bool> AdvanceAsync(
        CancellationToken cancellationToken
    )
    {
        EnsureLive(cancellationToken);

        if (_portionActive || !_currentExhausted)
        {
            throw new InvalidOperationException("Every Current portion must be exhausted before a role exchange.");
        }

        if (DiscoveryRounds)
        {
            _continuation = _roundEnd;
            _roundEnd = _sequence;
            _currentCount = _nextCount;
            _nextCount = 0;
            _currentExhausted = false;

            return _currentCount != 0;
        }

        var removed = await MySqlGraphCommand
            .ExecuteAsync(
                Session,
                $$"""DELETE FROM {{CurrentTable}} WHERE {{ScopePredicate()}}""",
                ScopeParameters(),
                cancellationToken)
            .ConfigureAwait(false);

        if (removed != _currentCount)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.SessionChanged,
                "The operation's Current ownership changed during graph execution.");
        }

        Session.Execution.Release(_currentCount);
        _currentCount = _nextCount;
        _nextCount = 0;
        (CurrentTable, NextTable) = (NextTable, CurrentTable);
        _continuation = 0;
        _currentExhausted = false;

        return _currentCount != 0;
    }

    internal IQueryable<Dictionary<string, object>> Root(
        string table
    )
    {
        var columnSql = string.Join(
            ", ",
            Columns()
                .Select(Quote));

        var sql = $$"""SELECT {{columnSql}} FROM {{table}} WHERE {{ScopePredicate()}}""";

        return Session
            .Context
            .Set<Dictionary<string, object>>(Session.Descriptor.Workset.NodeEntityName)
            .FromSqlRaw(sql, MySqlGraphSourceQuery.NativeParameters(Session, ScopeParameters()))
            .AsNoTracking();
    }

    internal TNodeKey Compose(
        object?[] components
    ) => _compose(components);

    protected string Quote(
        string identifier
    ) => Session
        .Context
        .GetService<ISqlGenerationHelper>()
        .DelimitIdentifier(identifier);

    protected IReadOnlyList<string> Columns() => s_prefixColumns
        .Concat(_graphParts.Select((_, index) => "G" + index.ToString(CultureInfo.InvariantCulture)))
        .Concat(Key.Components.Select((_, index) => "K" + index.ToString(CultureInfo.InvariantCulture)))
        .ToArray();

    internal IReadOnlyList<MySqlGraphParameter> ScopeParameters(
        string prefix = ""
    )
    {
        List<MySqlGraphParameter> result =
        [
            new(prefix + "op", _row.FindProperty("OperationId")!.GetRelationalTypeMapping(), OperationId, false),
        ];

        // WHY: ScopeParameters appends _graphParts entries directly in their existing traversal order.
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < _graphParts.Length; index++)
        {
            result.Add(
                new MySqlGraphParameter(
                    prefix + "g" + index.ToString(CultureInfo.InvariantCulture),
                    _graphKey!.Components[index].NativeMapping!,
                    _graphParts[index],
                    false));
        }

        return result;
    }

    internal string ScopePredicate(
        string? alias = null,
        string prefix = ""
    ) => $$"""
        {{Column("OperationId", alias)}} = @{{prefix}}op{{
            string.Concat(
                _graphParts.Select((_, index) => $$"""
                     AND {{
                         Column("G" + index.ToString(CultureInfo.InvariantCulture), alias)
                     }} = @{{prefix}}g{{
                         index.ToString(CultureInfo.InvariantCulture)
                     }}
                    """))
        }}
        """;

    private string Column(
        string name,
        string? alias = null
    ) => alias is null
        ? Quote(name)
        : Quote(alias) + "." + Quote(name);

    protected abstract ValueTask CleanupAsync(
        CancellationToken cancellationToken
    );

    protected async ValueTask<int> CleanupCommandAsync(
        string sql,
        IReadOnlyList<MySqlGraphParameter>? parameters,
        CancellationToken cancellationToken
    )
    {
        // WHY: Required cleanup must bypass the operation's canceled or exhausted execution checkpoint.
        return await Storage
            .ExecuteCleanupAsync(sql, parameters, cancellationToken)
            .ConfigureAwait(false);
    }

    public override async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        try
        {
            // WHY: Cleanup is independent of forward cancellation and uses the existing
            // Host/native command timeout without a second aggregate deadline.
            await CleanupAsync(CancellationToken.None)
                .ConfigureAwait(false);
        }
        catch (Exception failure)
        {
            RequiresHostAbort = true;
            RequiresSessionDiscard = Temporary || Session.Connection.DbConnection.State is not ConnectionState.Open;
            var state = new GraphQueryException(
                GraphQueryFailureReason.CleanupRequiresHostAbort,
                "Graph workset cleanup failed; the host must abort its work unit before continuing.")
            {
                Data =
                {
                    ["RequiresHostAbort"] = RequiresHostAbort,
                    ["RequiresSessionDiscard"] = RequiresSessionDiscard,
                },
            };

            throw new AggregateException(state, failure);
        }
        finally
        {
            Session.Execution.Release(
                _visitedCount
                + (DiscoveryRounds
                    ? 0
                    : _currentCount + _nextCount)
                + _pendingUnits
                + 1);

            _visitedCount = 0;
            _currentCount = 0;
            _nextCount = 0;
            _pendingUnits = 0;
        }
    }

    private async ValueTask InsertSeedAsync(
        TNodeKey key,
        CancellationToken cancellationToken
    )
    {
        Session.Execution.Retain(3);
        _pendingUnits += 2;

        try
        {
            var parameters = new List<MySqlGraphParameter>(ScopeParameters());
            var sequence = checked(++_sequence);
            parameters.Add(
                new MySqlGraphParameter(
                    "seq",
                    _row.FindProperty("Sequence")!.GetRelationalTypeMapping(),
                    sequence,
                    false));

            var values = MySqlGraphProjection.Split(Key, key);

            // WHY: Append values SQL fragments in their current coordinate order within InsertSeedAsync.
            // ReSharper disable once LoopCanBeConvertedToQuery
            for (var index = 0; index < values.Length; index++)
            {
                parameters.Add(
                    new MySqlGraphParameter(
                        "k" + index.ToString(CultureInfo.InvariantCulture),
                        Key.Components[index].NativeMapping!,
                        values[index],
                        false));
            }

            var columns = string.Join(
                ", ",
                Columns()
                    .Select(Quote));

            var graphArguments = string.Concat(
                _graphParts.Select((_, index) =>
                    $$""", @g{{index.ToString(CultureInfo.InvariantCulture)}}"""));

            var keyArguments = string.Concat(
                values.Select((_, index) =>
                    $$""", @k{{index.ToString(CultureInfo.InvariantCulture)}}"""));

            var arguments = $$"""@op, @seq{{graphArguments}}{{keyArguments}}""";

            await ExecuteBatchCommandAsync(
                    $$"""INSERT INTO {{VisitedTable}} ({{columns}}) VALUES ({{arguments}})""",
                    parameters,
                    cancellationToken,

                    // WHY: The native affected-row count must match the expected effect.
                    // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Local
                    affected =>
                    {
                        if (affected != 1)
                        {
                            throw new InvalidOperationException("The native seed did not create one visited row.");
                        }

                        _visitedCount++;
                        _pendingUnits--;
                    })
                .ConfigureAwait(false);

            await ExecuteBatchCommandAsync(
                    $$"""INSERT INTO {{CurrentTable}} ({{columns}}) VALUES ({{arguments}})""",
                    parameters,
                    cancellationToken,

                    // WHY: The native affected-row count must match the expected effect.
                    // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Local
                    affected =>
                    {
                        if (affected != 1)
                        {
                            throw new InvalidOperationException("The native seed did not create one Current row.");
                        }

                        _currentCount++;
                        _pendingUnits--;
                    })
                .ConfigureAwait(false);

            Session.Validate(cancellationToken);
        }
        catch
        {
            _failed = true;

            throw;
        }
        finally
        {
            Session.Execution.Release(1);
        }
    }

    private void EnsureLive(
        CancellationToken cancellationToken
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_failed)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.InvalidRequest,
                "A failed native workset must be cleaned before the host continues.");
        }

        Session.Validate(cancellationToken);
    }

    private async ValueTask<long> AddBatchAsync(
        ReadOnlyMemory<TNodeKey> keys,
        CancellationToken cancellationToken
    )
    {
        var capacity = keys.Length;
        Session.Execution.Retain(2L * capacity + 1);
        var pendingBefore = _pendingUnits;
        _pendingUnits += 2L * capacity;

        try
        {
            var sequenceMapping = _row.FindProperty("Sequence")!.GetRelationalTypeMapping();
            var first = _sequence;
            var columns = Columns();
            var columnSql = string.Join(", ", columns.Select(Quote));

            if (IdentityKeyed)
            {
                var parameters = new List<MySqlGraphParameter>(ScopeParameters());
                var rows = new string[capacity];

                for (var index = 0; index < capacity; index++)
                {
                    var suffix = index.ToString(CultureInfo.InvariantCulture);
                    var sequenceName = "s" + suffix;
                    parameters.Add(new MySqlGraphParameter(sequenceName, sequenceMapping, checked(++_sequence), false));
                    var values = MySqlGraphProjection.Split(Key, keys.Span[index]);
                    var arguments = new List<string>
                    {
                        "@op",
                        $$"""@{{sequenceName}}""",
                    };

                    for (var component = 0; component < _graphParts.Length; component++)
                    {
                        arguments.Add($$"""@g{{component.ToString(CultureInfo.InvariantCulture)}}""");
                    }

                    for (var component = 0; component < values.Length; component++)
                    {
                        var name = "k" + suffix + "_" + component.ToString(CultureInfo.InvariantCulture);
                        parameters.Add(
                            new MySqlGraphParameter(
                                name,
                                Key.Components[component].NativeMapping!,
                                values[component],
                                false));

                        arguments.Add($$"""@{{name}}""");
                    }

                    rows[index] = $$"""({{string.Join(", ", arguments)}})""";
                }

                // WHY: A no-op duplicate update preserves the first attempt's Sequence
                // without suppressing other errors.
                await ExecuteBatchCommandAsync(
                        $$"""
                        INSERT INTO {{NextTable}} ({{columnSql}}) VALUES {{string.Join(", ", rows)}}
                         ON DUPLICATE KEY UPDATE {{Quote("Sequence")}} = {{Quote("Sequence")}}
                        """,
                        parameters,
                        cancellationToken)
                    .ConfigureAwait(false);

                parameters.Clear();
                Array.Clear(rows);
            }
            else
            {
                await AppendReferenceCandidatesAsync(keys, columnSql, sequenceMapping, cancellationToken)
                    .ConfigureAwait(false);
            }

            // WHY: The bounded reservation covers staging+Next first, then Visited+Next after staging is released.
            var rangeParameters = new List<MySqlGraphParameter>(ScopeParameters())
            {
                new("lo", sequenceMapping, first, false),
                new("hi", sequenceMapping, _sequence, false),
            };

            var range = $$"""
                {{ScopePredicate("n")}} AND {{Column("Sequence", "n")}} > @lo AND {{Column("Sequence", "n")}}
                 <= @hi
                """;

            var identity = columns
                .Where(name => name != "Sequence")
                .ToArray();

            var join = string.Join(
                " AND ",
                identity.Select(name =>
                    $$"""{{Column(name, "n")}} = {{Column(name, "v")}}"""));

            var removed = 0;
            await ExecuteBatchCommandAsync(
                    $$"""
                    DELETE {{Quote("n")}} FROM {{NextTable}} AS {{Quote("n")}} INNER JOIN {{VisitedTable}}
                     AS {{Quote("v")}} ON {{join}} WHERE {{range}}
                    """,
                    rangeParameters,
                    cancellationToken,
                    affected =>
                    {
                        if (affected < 0
                            || affected > capacity)
                        {
                            throw new InvalidOperationException(
                                "Native workset deletion returned an impossible count.");
                        }

                        removed = affected;
                        _pendingUnits -= removed;
                        Session.Execution.Release(removed);
                    })
                .ConfigureAwait(false);

            var inserted = 0;
            await ExecuteBatchCommandAsync(
                    $$"""
                    INSERT INTO {{VisitedTable}} ({{columnSql}}) SELECT {{
                        string.Join(", ", columns.Select(name => Column(name, "n")))
                    }} FROM {{NextTable}} AS
                     {{Quote("n")}} WHERE {{range}}
                    """,
                    rangeParameters,
                    cancellationToken,
                    affected =>
                    {
                        if (affected < 0
                            || affected > capacity - removed)
                        {
                            throw new InvalidOperationException(
                                "Native workset insertion returned an impossible count.");
                        }

                        inserted = affected;
                        _nextCount += inserted;
                        _visitedCount += inserted;
                        _pendingUnits -= 2L * inserted;
                    })
                .ConfigureAwait(false);

            var unused = _pendingUnits - pendingBefore;
            _pendingUnits = pendingBefore;
            Session.Execution.Release(unused);
            Session.Validate(cancellationToken);

            return inserted;
        }
        catch
        {
            // WHY: Unknown native completion keeps its worst-case row ownership reserved until actual cleanup.
            _failed = true;

            throw;
        }
        finally
        {
            Session.Execution.Release(1);
        }
    }

    private async ValueTask AppendReferenceCandidatesAsync(
        ReadOnlyMemory<TNodeKey> keys,
        string columns,
        RelationalTypeMapping sequenceMapping,
        CancellationToken cancellationToken
    )
    {
        // WHY: This qualified MySQL session creates MySqlCommand; its DisposeAsync only calls synchronous Dispose.
        // ReSharper disable once UseAwaitUsing
        using var binding = Session
            .Context
            .Database
            .GetDbConnection()
            .CreateCommand();

        for (var index = 0; index < keys.Length; index++)
        {
            var parameters = new List<MySqlGraphParameter>(ScopeParameters())
            {
                new("seq", sequenceMapping, checked(++_sequence), false),
            };

            var values = MySqlGraphProjection.Split(Key, keys.Span[index]);
            List<string> arguments =
            [
                "@op",
                "@seq",
            ];

            for (var component = 0; component < _graphParts.Length; component++)
            {
                arguments.Add($$"""@g{{component.ToString(CultureInfo.InvariantCulture)}}""");
            }

            for (var component = 0; component < values.Length; component++)
            {
                var name = "k" + component.ToString(CultureInfo.InvariantCulture);
                parameters.Add(
                    new MySqlGraphParameter(
                        name,
                        Key.Components[component].NativeMapping!,
                        values[component],
                        false));

                arguments.Add($$"""@{{name}}""");
            }

            // WHY: Membership and insertion replay one prepared native input without encoding a Host value twice.
            for (var parameterIndex = 0; parameterIndex < parameters.Count; parameterIndex++)
            {
                var parameter = parameters[parameterIndex];
                var native = MySqlGraphCommand.BindNativeParameter(binding, parameter) as MySqlParameter
                    ?? throw new InvalidOperationException("A workset candidate requires its actual native input.");

                parameters[parameterIndex] = parameter with
                {
                    Value = MySqlGraphNativeParameter
                        .CaptureNative(native)
                        .RetainInputValue(),
                };
            }

            if (await ContainsReferenceCandidateAsync(parameters, cancellationToken)
                .ConfigureAwait(false))
            {
                continue;
            }

            await ExecuteBatchCommandAsync(
                    $$"""
                    INSERT INTO {{NextTable}} ({{columns}}) VALUES ({{string.Join(", ", arguments)}})
                    """,
                    parameters,
                    cancellationToken,
                    affected =>
                    {
                        if (affected != 1)
                        {
                            throw new InvalidOperationException(
                                "Native workset admission did not create one Next row.");
                        }
                    })
                .ConfigureAwait(false);
        }
    }

    private async ValueTask<bool> ContainsReferenceCandidateAsync(
        IReadOnlyList<MySqlGraphParameter> parameters,
        CancellationToken cancellationToken
    )
    {
        var equality = string.Join(
            " AND ",
            Key.Components.Select((_, index) =>
                $$"""
                {{
                    Quote("K" + index.ToString(CultureInfo.InvariantCulture))
                }} = @k{{
                    index.ToString(CultureInfo.InvariantCulture)
                }}
                """));

        // WHY: One operation exclusively owns its rows. Each physical TEMP occurs once in this native proof.
        var sql = DiscoveryRounds
            ? $$"""
            SELECT EXISTS (SELECT 1 FROM {{VisitedTable}} WHERE {{ScopePredicate()}} AND {{equality}})
            """
            : $$"""
            SELECT EXISTS (SELECT 1 FROM {{NextTable}} WHERE {{ScopePredicate()}} AND
             {{equality}}) OR EXISTS (SELECT 1 FROM {{VisitedTable}} WHERE {{ScopePredicate()}} AND
             {{equality}})
            """;

        var exists = false;
        RelationalDataReader? reader = null;
        Exception? failure = null;

        try
        {
            reader = await MySqlGraphCommand
                .ReadAsync(Session, sql, parameters, cancellationToken)
                .ConfigureAwait(false);

            if (!await reader
                .DbDataReader
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                throw new InvalidOperationException("The native candidate-existence proof returned no scalar row.");
            }

            exists = reader.DbDataReader.GetBoolean(0);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await GraphReadCleanup
            .CaptureAsync(reader, failure)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(failure);
        Session.Validate(cancellationToken);

        return exists;
    }

    private async ValueTask<int> ExecuteBatchCommandAsync(
        string sql,
        IReadOnlyList<MySqlGraphParameter> parameters,
        CancellationToken cancellationToken,
        Action<int>? observe = null
    )
    {
        Session.Validate(cancellationToken);
        var (command, values) = MySqlGraphCommand.Create(Session, sql, parameters);
        var affected = await command
            .ExecuteNonQueryAsync(values, cancellationToken)
            .ConfigureAwait(false);

        observe?.Invoke(affected);
        Session.ReadScope.Validate();

        // WHY: Any native warning makes an exact private-state transition unproved, including under non-strict SQL.
        var (warnings, warningValues) = MySqlGraphCommand.Create(Session, "SHOW COUNT(*) WARNINGS");
        RelationalDataReader? reader = null;
        Exception? failure = null;

        try
        {
            reader = await warnings
                .ExecuteReaderAsync(warningValues, cancellationToken)
                .ConfigureAwait(false);

            if (!await reader
                    .DbDataReader
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false)
                || reader.DbDataReader.GetInt64(0) != 0)
            {
                throw new InvalidOperationException("A native workset command returned warnings or no warning proof.");
            }
        }
        catch (Exception original)
        {
            failure = original;
        }

        // WHY: Losing the failed warning observation would hide why the preceding state transition is unproved.
        failure = await GraphReadCleanup
            .CaptureAsync(reader, failure)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(failure);
        Session.ReadScope.Validate();

        return affected;
    }

    private async ValueTask<bool> AlreadyVisitedAsync(
        ReadOnlyMemory<TNodeKey> keys,
        CancellationToken cancellationToken
    )
    {
        var parameters = new List<MySqlGraphParameter>(ScopeParameters());
        var inputs = new string[keys.Length];

        for (var index = 0; index < keys.Length; index++)
        {
            var values = MySqlGraphProjection.Split(Key, keys.Span[index]);
            var fields = new string[values.Length];

            for (var component = 0; component < values.Length; component++)
            {
                var name = "p"
                    + index.ToString(CultureInfo.InvariantCulture)
                    + "_"
                    + component.ToString(CultureInfo.InvariantCulture);

                parameters.Add(
                    new MySqlGraphParameter(
                        name,
                        Key.Components[component].NativeMapping!,
                        values[component],
                        false));

                fields[component] = $$"""
                    @{{name}} AS {{
                        Quote(
                            "K"
                            + component.ToString(CultureInfo.InvariantCulture))
                    }}
                    """;
            }

            inputs[index] = $$"""SELECT {{string.Join(", ", fields)}}""";
        }

        var equality = string.Join(
            " AND ",
            Key.Components.Select((_, index) =>
            {
                var name = "K" + index.ToString(CultureInfo.InvariantCulture);

                return $$"""{{Column(name, "v")}} = {{Column(name, "p")}}""";
            }));

        var sql = $$"""
            SELECT NOT EXISTS (SELECT 1 FROM ({{string.Join(" UNION ALL ", inputs)}}) AS {{Quote("p")}} WHERE
             NOT EXISTS (SELECT 1 FROM {{VisitedTable}} AS {{Quote("v")}} WHERE {{ScopePredicate("v")}} AND
             {{equality}}))
            """;

        var result = false;
        RelationalDataReader? reader = null;
        Exception? failure = null;

        try
        {
            reader = await MySqlGraphCommand
                .ReadAsync(Session, sql, parameters, cancellationToken)
                .ConfigureAwait(false);

            if (!await reader
                .DbDataReader
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                throw new InvalidOperationException("The native visited-existence proof returned no scalar row.");
            }

            result = reader.DbDataReader.GetBoolean(0);
        }
        catch (Exception original)
        {
            failure = original;
        }

        // WHY: Native reader disposal must retain an earlier observation or cancellation failure.
        failure = await GraphReadCleanup
            .CaptureAsync(reader, failure)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(failure);
        Session.Validate(cancellationToken);

        return result;
    }

    private static Func<object?[], TNodeKey> CreateComposer(
        GraphKeyDescriptor key
    )
    {
        var parts = Expression.Parameter(typeof(object[]), "parts");
        var composed = key.Compose is { } compose
            ? MySqlGraphProjection.Apply(compose, parts)
            : Expression.Convert(Expression.ArrayIndex(parts, Expression.Constant(0)), typeof(TNodeKey));

        return Expression
            .Lambda<Func<object?[], TNodeKey>>(composed, parts)
            .Compile();
    }
}
