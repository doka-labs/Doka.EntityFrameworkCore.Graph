namespace Doka.Graph.Providers.Tests;

// WHY: Releasing it runs database I/O (closing the native connection and its data source), which this code performs
// only through asynchronous APIs; a synchronous Dispose could only block on that I/O.
/// <summary>
/// Owns one real native connection and observes its test-local command activity without retaining SQL.
/// </summary>
internal sealed class ProviderNativeCommandProbe : IAsyncDisposable
{
    private const string Executing = "db.client.operation.npgsql.executing";
    private const string Failed = "db.client.operation.failed";
    private const string Written = "db.client.operation.npgsql.bytes_written";
    private const string BytesReadMetric = "db.client.operation.npgsql.bytes_read";
    private readonly NpgsqlDataSource? _dataSource;
    private readonly MeterListener? _listener;
    private readonly string? _poolName;
    private long _cleanup;
    private long _ddl;
    private int _detached;
    private int _disposed;
    private long _dml;
    private long _failures;
    private long _other;
    private long _queries;
    private long _read;
    private long _starts;
    private long _stops;
    private long _written;

    private ProviderNativeCommandProbe(
        DbConnection connection,
        NpgsqlDataSource? dataSource = null,
        string? poolName = null
    )
    {
        Connection = connection;
        _dataSource = dataSource;
        _poolName = poolName;

        if (dataSource is not null)
        {
            _listener = new MeterListener();
            _listener.InstrumentPublished = (instrument, listener) =>
            {
                if (instrument.Meter.Name == "Npgsql"
                    && instrument.Name is Executing or Failed or Written or BytesReadMetric)
                {
                    listener.EnableMeasurementEvents(instrument);
                }
            };

            _listener.SetMeasurementEventCallback<int>((instrument, value, tags, _) =>
            {
                if (!Owns(tags))
                {
                    return;
                }

                if (instrument.Name == Executing)
                {
                    if (value > 0)
                    {
                        Interlocked.Add(ref _starts, value);
                    }
                    else
                    {
                        Interlocked.Add(ref _stops, -value);
                    }
                }
                else if (instrument.Name == Failed)
                {
                    Interlocked.Add(ref _failures, value);
                }
            });

            _listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) =>
            {
                if (!Owns(tags))
                {
                    return;
                }

                if (instrument.Name == Written)
                {
                    Interlocked.Add(ref _written, value);
                }
                else if (instrument.Name == BytesReadMetric)
                {
                    Interlocked.Add(ref _read, value);
                }
            });

            _listener.Start();
        }
    }

    internal DbConnection Connection { get; }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        Detach();

        try
        {
            await Connection.DisposeAsync();
        }
        finally
        {
            if (_dataSource is not null)
            {
                await _dataSource.DisposeAsync();
            }
        }
    }

    /// <summary>
    /// Opens a fixture-owned connection; private data-source names isolate parallel PostgreSQL tests.
    /// </summary>
    internal static async Task<ProviderNativeCommandProbe> OpenAsync(
        ProviderDatabase database,
        CancellationToken cancellationToken
    )
    {
        await using var metadata = database.CreateContext();
        var connectionString = metadata.Database.GetConnectionString()
            ?? throw new InvalidOperationException("The fixture has no native connection string.");

        NpgsqlDataSource? dataSource = null;
        string? poolName = null;
        DbConnection connection;

        if (database.Target.IsPostgres)
        {
            poolName = "graph-probe-"
                + Guid
                    .NewGuid()
                    .ToString("N", CultureInfo.InvariantCulture);

            dataSource = new NpgsqlDataSourceBuilder(connectionString) { Name = poolName }.Build();
            connection = dataSource.CreateConnection();
        }
        else
        {
            connection = database.Target.IsSqlite
                ? new SqliteConnection(connectionString)
                : new SqlConnection(connectionString);
        }

        var probe = new ProviderNativeCommandProbe(connection, dataSource, poolName);

        try
        {
            await connection.OpenAsync(cancellationToken);

            if (connection is SqliteConnection sqlite)
            {
                // WHY: The native handle also sees direct ADO workspace commands which EF interceptors miss.
                raw.sqlite3_trace(sqlite.Handle, (_, statement) => probe.Trace(statement), null);
            }
            else if (connection is SqlConnection sqlServer)
            {
                // WHY: SqlClient counts prepared and unprepared command executions per connection once statistics are
                // enabled, including direct ADO commands that EF interceptors miss.
                // https://learn.microsoft.com/sql/connect/ado-net/sql/provider-statistics-sql-server
                sqlServer.StatisticsEnabled = true;
            }

            return probe;
        }
        catch
        {
            await probe.DisposeAsync();

            throw;
        }
    }

    internal Sample Capture() => new(
        true switch
        {
            _ when Connection is SqliteConnection => "sqlite-statement-start",
            _ when _dataSource is not null => "npgsql-command-execution",
            _ when Connection is SqlConnection => "sqlclient-command-execution",
            _ => "unavailable",
        },
        Connection is SqlConnection sqlServer
            ? SqlClientExecutions(sqlServer)
            : Interlocked.Read(ref _starts),
        _dataSource is not null
            ? Interlocked.Read(ref _stops)
            : null,
        _dataSource is not null
            ? Interlocked.Read(ref _failures)
            : null,
        _dataSource is not null
            ? Interlocked.Read(ref _written)
            : null,
        _dataSource is not null
            ? Interlocked.Read(ref _read)
            : null,
        Connection is SqliteConnection
            ? new StatementKinds(
                Interlocked.Read(ref _ddl),
                Interlocked.Read(ref _dml),
                Interlocked.Read(ref _queries),
                Interlocked.Read(ref _cleanup),
                Interlocked.Read(ref _other))
            : null);

    /// <summary>Stops observation before connection disposal; subsequent commands must not change counters.</summary>
    internal void Detach()
    {
        if (Interlocked.Exchange(ref _detached, 1) != 0)
        {
            return;
        }

        if (Connection is SqliteConnection { State: ConnectionState.Open } sqlite)
        {
            raw.sqlite3_trace(sqlite.Handle, (strdelegate_trace?)null, null);
        }
        else if (Connection is SqlConnection sqlServer)
        {
            // WHY: Disabled statistics keep the values collected up to this point.
            // https://learn.microsoft.com/sql/connect/ado-net/sql/provider-statistics-sql-server
            sqlServer.StatisticsEnabled = false;
        }

        _listener?.Dispose();
    }

    private bool Owns(
        ReadOnlySpan<KeyValuePair<string, object?>> tags
    )
    {
        if (Volatile.Read(ref _detached) != 0)
        {
            return false;
        }

        foreach (var tag in tags)
        {
            if (tag.Key == "db.client.connection.pool.name")
            {
                return tag.Value is string name
                    && string.Equals(
                        name,
                        _poolName,
                        StringComparison.Ordinal);
            }
        }

        return false;
    }

    private static long SqlClientExecutions(
        SqlConnection connection
    )
    {
        var statistics = connection.RetrieveStatistics();

        return Convert.ToInt64(statistics["PreparedExecs"], CultureInfo.InvariantCulture)
            + Convert.ToInt64(statistics["UnpreparedExecs"], CultureInfo.InvariantCulture);
    }

    private void Trace(
        string statement
    )
    {
        if (Volatile.Read(ref _detached) != 0)
        {
            return;
        }

        Interlocked.Increment(ref _starts);
        var text = statement
            .AsSpan()
            .TrimStart();

        var end = text.IndexOfAny(' ', '\r', '\n');
        var verb = end < 0
            ? text
            : text[..end];

        // WHY: These disjoint categories describe native statement starts, never successful completions.
        // Cleanup is the physical DROP category; DELETE remains DML even when it empties a workset.
        if (verb.Equals("DROP", StringComparison.OrdinalIgnoreCase))
        {
            Interlocked.Increment(ref _cleanup);
        }
        else if (verb.Equals("CREATE", StringComparison.OrdinalIgnoreCase)
            || verb.Equals("ALTER", StringComparison.OrdinalIgnoreCase))
        {
            Interlocked.Increment(ref _ddl);
        }
        else if (verb.Equals("INSERT", StringComparison.OrdinalIgnoreCase)
            || verb.Equals("UPDATE", StringComparison.OrdinalIgnoreCase)
            || verb.Equals("DELETE", StringComparison.OrdinalIgnoreCase))
        {
            Interlocked.Increment(ref _dml);
        }
        else if (verb.Equals("SELECT", StringComparison.OrdinalIgnoreCase)
            || verb.Equals("PRAGMA", StringComparison.OrdinalIgnoreCase))
        {
            Interlocked.Increment(ref _queries);
        }
        else
        {
            Interlocked.Increment(ref _other);
        }
    }

    /// <summary>Retains numeric counters only; protocol bytes are not SQL bytes or round trips.</summary>
    internal sealed record Sample(
        string Granularity,
        long Starts,
        long? Stops,
        long? Failures,
        long? ProtocolBytesWritten,
        long? ProtocolBytesRead,
        StatementKinds? Statements
    )
    {
        internal Sample Since(
            Sample previous
        ) => new(
            Granularity,
            Starts - previous.Starts,
            Stops - previous.Stops,
            Failures - previous.Failures,
            ProtocolBytesWritten - previous.ProtocolBytesWritten,
            ProtocolBytesRead - previous.ProtocolBytesRead,
            Statements is { } current && previous.Statements is { } old
                ? new StatementKinds(
                    current.Ddl - old.Ddl,
                    current.Dml - old.Dml,
                    current.Read - old.Read,
                    current.CleanupDrop - old.CleanupDrop,
                    current.Other - old.Other)
                : null);
    }

    internal sealed record StatementKinds(
        long Ddl,
        long Dml,
        long Read,
        long CleanupDrop,
        long Other
    );
}
