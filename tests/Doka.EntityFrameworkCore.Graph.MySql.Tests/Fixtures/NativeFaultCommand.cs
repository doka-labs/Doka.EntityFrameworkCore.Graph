using System.Diagnostics.CodeAnalysis;

namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Wraps a real native command while exposing only deterministic owned-resource failures.</summary>
internal sealed class NativeFaultCommand : DbCommand
{
    private readonly Exception? _commandFailure;
    private readonly DbCommand _inner;
    private readonly Exception? _readFailure;
    private readonly Exception? _readerFailure;

    public NativeFaultCommand(
        DbCommand inner,
        Exception? readFailure,
        Exception? readerFailure,
        Exception? commandFailure
    )
    {
        _inner = inner;
        _readFailure = readFailure;
        _readerFailure = readerFailure;
        _commandFailure = commandFailure;
    }

    internal bool Executed { get; private set; }
    internal bool InnerDisposed { get; private set; }
    internal NativeFaultReader? Reader { get; private set; }

    /// <inheritdoc />
    [AllowNull]
    public override string CommandText
    {
        get => _inner.CommandText;
        set => _inner.CommandText = value;
    }

    /// <inheritdoc />
    public override int CommandTimeout
    {
        get => _inner.CommandTimeout;
        set => _inner.CommandTimeout = value;
    }

    /// <inheritdoc />
    public override CommandType CommandType
    {
        get => _inner.CommandType;
        set => _inner.CommandType = value;
    }

    /// <inheritdoc />
    public override bool DesignTimeVisible
    {
        get => _inner.DesignTimeVisible;
        set => _inner.DesignTimeVisible = value;
    }

    /// <inheritdoc />
    public override UpdateRowSource UpdatedRowSource
    {
        get => _inner.UpdatedRowSource;
        set => _inner.UpdatedRowSource = value;
    }

    /// <inheritdoc />
    protected override DbConnection? DbConnection
    {
        get => _inner.Connection;
        set => _inner.Connection = value;
    }

    /// <inheritdoc />
    protected override DbTransaction? DbTransaction
    {
        get => _inner.Transaction;
        set => _inner.Transaction = value;
    }

    /// <inheritdoc />
    protected override DbParameterCollection DbParameterCollection => _inner.Parameters;

    /// <inheritdoc />
    public override void Cancel() => _inner.Cancel();

    /// <inheritdoc />
    public override int ExecuteNonQuery() => _inner.ExecuteNonQuery();

    /// <inheritdoc />
    public override object? ExecuteScalar() => _inner.ExecuteScalar();

    /// <inheritdoc />
    public override void Prepare() => _inner.Prepare();

    /// <inheritdoc />
    protected override DbParameter CreateDbParameter() => _inner.CreateParameter();

    /// <inheritdoc />
    protected override DbDataReader ExecuteDbDataReader(
        CommandBehavior behavior
    ) => _inner.ExecuteReader(behavior);

    /// <inheritdoc />
    protected override async Task<DbDataReader> ExecuteDbDataReaderAsync(
        CommandBehavior behavior,
        CancellationToken cancellationToken
    )
    {
        var reader = await _inner.ExecuteReaderAsync(behavior, cancellationToken);
        Executed = true;
        Reader = new NativeFaultReader(reader, _readFailure, _readerFailure);

        return Reader;
    }

    /// <inheritdoc />
    public override async ValueTask DisposeAsync()
    {
        try
        {
            await _inner.DisposeAsync();
            InnerDisposed = true;

            if (_commandFailure is not null)
            {
                throw _commandFailure;
            }
        }
        finally
        {
            await base.DisposeAsync();
        }
    }
}

/// <summary>Releases a real native reader before exposing an independent cleanup failure.</summary>
internal sealed class NativeFaultReader
    : ForwardingDbDataReader
{
    private readonly Exception? _cleanupFailure;
    private readonly Exception? _readFailure;

    public NativeFaultReader(
        DbDataReader inner,
        Exception? readFailure,
        Exception? cleanupFailure
    )
        : base(inner)
    {
        _readFailure = readFailure;
        _cleanupFailure = cleanupFailure;
    }

    internal bool InnerDisposed { get; private set; }
    internal int ManagedReadCalls { get; private set; }

    /// <inheritdoc />
    public override bool Read()
    {
        ManagedReadCalls++;

        return _readFailure is null
            ? Inner.Read()
            : throw _readFailure;
    }

    /// <inheritdoc />
    public override Task<bool> ReadAsync(
        CancellationToken cancellationToken
    )
    {
        ManagedReadCalls++;

        return _readFailure is null
            ? Inner.ReadAsync(cancellationToken)
            : Task.FromException<bool>(_readFailure);
    }

    /// <inheritdoc />
    protected override async ValueTask DisposeReaderAsync()
    {
        // WHY: The cleanup failure must be real to the consumer without leaking the actual
        // server reader. Subsequent native commands independently verify it has been released.
        await Inner.DisposeAsync();
        InnerDisposed = true;

        if (_cleanupFailure is not null)
        {
            throw _cleanupFailure;
        }
    }

    protected override void DisposeReader(
        bool disposing
    )
    {
        if (disposing)
        {
            Inner.Dispose();
            InnerDisposed = true;

            if (_cleanupFailure is not null)
            {
                throw _cleanupFailure;
            }
        }
    }
}
