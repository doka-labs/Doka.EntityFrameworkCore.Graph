namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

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
