namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Observes executed EF commands, reader overlap and actual host-object construction.</summary>
internal sealed class NativeCommandProbe : DbCommandInterceptor
{
    // WHY: Entity constructors and the shared interceptor reach this probe without a test parameter; AsyncLocal scopes
    // it to the current test's asynchronous flow.
    private static readonly AsyncLocal<NativeCommandProbe?> s_current = new();
    private readonly List<NativeCommandObservation> _commands = [];
    private readonly Lock _gate = new();
    private readonly Dictionary<Guid, DbConnection> _readers = [];
    private int _hostConstructions;
    private int _hostMaterializations;
    private int _queryCompilations;

    internal static IMaterializationInterceptor SharedMaterialization { get; } = new MaterializationObserver();
    internal static IQueryExpressionInterceptor SharedCompilation { get; } = new CompilationObserver();

    internal IReadOnlyList<NativeCommandObservation> Commands
    {
        get
        {
            lock (_gate)
            {
                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                return Array.AsReadOnly(_commands.ToArray());
            }
        }
    }

    internal int HostConstructions => Volatile.Read(ref _hostConstructions);
    internal int HostMaterializations => Volatile.Read(ref _hostMaterializations);
    internal int QueryCompilations => Volatile.Read(ref _queryCompilations);

    internal int OpenReaders
    {
        get
        {
            lock (_gate)
            {
                return _readers.Count;
            }
        }
    }

    internal IDisposable Observe()
    {
        lock (_gate)
        {
            if (_readers.Count != 0)
            {
                throw new InvalidOperationException("A setup reader remained open before native observation.");
            }

            _commands.Clear();
        }

        Interlocked.Exchange(ref _hostConstructions, 0);
        Interlocked.Exchange(ref _hostMaterializations, 0);
        Interlocked.Exchange(ref _queryCompilations, 0);
        var previous = s_current.Value;
        s_current.Value = this;

        return new Observation(previous);
    }

    internal static void ObserveConstruction()
    {
        if (s_current.Value is { } current)
        {
            Interlocked.Increment(ref current._hostConstructions);
        }
    }

    public override InterceptionResult<DbDataReader> ReaderExecuting(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result
    )
    {
        Record(command, "reader");

        return result;
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default
    )
    {
        Record(command, "reader");

        return ValueTask.FromResult(result);
    }

    public override InterceptionResult<object> ScalarExecuting(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<object> result
    )
    {
        Record(command, "scalar");

        return result;
    }

    public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<object> result,
        CancellationToken cancellationToken = default
    )
    {
        Record(command, "scalar");

        return ValueTask.FromResult(result);
    }

    public override InterceptionResult<int> NonQueryExecuting(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<int> result
    )
    {
        Record(command, "nonquery");

        return result;
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default
    )
    {
        Record(command, "nonquery");

        return ValueTask.FromResult(result);
    }

    public override DbDataReader ReaderExecuted(
        DbCommand command,
        CommandExecutedEventData eventData,
        DbDataReader result
    )
    {
        RegisterReader(command, eventData.CommandId);

        return result;
    }

    public override ValueTask<DbDataReader> ReaderExecutedAsync(
        DbCommand command,
        CommandExecutedEventData eventData,
        DbDataReader result,
        CancellationToken cancellationToken = default
    )
    {
        RegisterReader(command, eventData.CommandId);

        return ValueTask.FromResult(result);
    }

    public override InterceptionResult DataReaderClosing(
        DbCommand command,
        DataReaderClosingEventData eventData,
        InterceptionResult result
    )
    {
        ReleaseReader(eventData.CommandId);

        return result;
    }

    public override ValueTask<InterceptionResult> DataReaderClosingAsync(
        DbCommand command,
        DataReaderClosingEventData eventData,
        InterceptionResult result
    )
    {
        ReleaseReader(eventData.CommandId);

        return ValueTask.FromResult(result);
    }

    public override InterceptionResult DataReaderDisposing(
        DbCommand command,
        DataReaderDisposingEventData eventData,
        InterceptionResult result
    )
    {
        ReleaseReader(eventData.CommandId);

        return result;
    }

    private void Record(
        DbCommand command,
        string kind
    )
    {
        var parameters = command
            .Parameters
            .Cast<DbParameter>()
            .Select(parameter => new NativeParameterObservation(
                parameter.ParameterName,
                parameter.DbType,
                parameter is MySqlParameter native
                    ? native.MySqlDbType.ToString()
                    : parameter.DbType.ToString(),
                parameter.Size,
                parameter.Precision,
                parameter.Scale,
                parameter.Value switch
                {
                    byte[] bytes => bytes.Clone(),
                    DBNull => null,
                    _ => parameter.Value,
                }))
            .ToArray();

        lock (_gate)
        {
            var open = _readers.Values.Count(connection => ReferenceEquals(connection, command.Connection));
            _commands.Add(
                new NativeCommandObservation(
                    kind,
                    command.CommandText,
                    Array.AsReadOnly(parameters),
                    command.Transaction is not null,
                    open));
        }
    }

    private void RegisterReader(
        DbCommand command,
        Guid commandId
    )
    {
        if (command.Connection is { } connection)
        {
            lock (_gate)
            {
                _readers.Add(commandId, connection);
            }
        }
    }

    private void ReleaseReader(
        Guid commandId
    )
    {
        lock (_gate)
        {
            _readers.Remove(commandId);
        }
    }

    private static bool Registered(
        DbContext context,
        NativeCommandProbe current
    ) => context
        .GetService<IDbContextOptions>()
        .Extensions
        .OfType<CoreOptionsExtension>()
        .SelectMany(extension => extension.Interceptors ?? [])
        .Any(interceptor => ReferenceEquals(interceptor, current));

    private sealed class Observation : IDisposable
    {
        private readonly NativeCommandProbe? _previous;

        internal Observation(
            NativeCommandProbe? previous
        )
        {
            _previous = previous;
        }

        public void Dispose() => s_current.Value = _previous;
    }

    /// <summary>Resolves the current context's command probe without retaining context state.</summary>
    private sealed class MaterializationObserver : IMaterializationInterceptor
    {
        public InterceptionResult<object> CreatingInstance(
            MaterializationInterceptionData materializationData,
            InterceptionResult<object> result
        )
        {
            if (s_current.Value is { } current
                && typeof(INativeHostEntity).IsAssignableFrom(materializationData.EntityType.ClrType))
            {
                // WHY: Keep singleton identity stable while preventing cross-database observation attribution.
                if (Registered(materializationData.Context, current))
                {
                    Interlocked.Increment(ref current._hostMaterializations);
                }
            }

            return result;
        }
    }

    /// <summary>Counts actual compiler callbacks without creating a singleton identity for each cache test.</summary>
    private sealed class CompilationObserver : IQueryExpressionInterceptor
    {
        public Expression QueryCompilationStarting(
            Expression queryExpression,
            QueryExpressionEventData eventData
        )
        {
            // WHY: EF includes singleton interceptor identity in its service-provider cache key.
            // Observation state belongs to the current test flow and its actual registered database probe.
            if (s_current.Value is { } current
                && eventData.Context is { } context
                && Registered(context, current))
            {
                Interlocked.Increment(ref current._queryCompilations);
            }

            return queryExpression;
        }
    }
}

internal sealed record NativeParameterObservation(
    string Name,
    DbType DbType,
    string NativeType,
    int Size,
    byte Precision,
    byte Scale,
    object? Value
);

internal sealed record NativeCommandObservation(
    string Kind,
    string Sql,
    IReadOnlyList<NativeParameterObservation> Parameters,
    bool HasTransaction,
    int OpenReadersAtStart
);
