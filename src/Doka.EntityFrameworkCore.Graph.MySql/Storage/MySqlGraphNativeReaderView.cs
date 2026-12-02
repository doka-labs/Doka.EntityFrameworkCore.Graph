namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Reads only the original native result while retaining a returned Host cleanup owner.</summary>
internal sealed partial class MySqlGraphNativeReaderView : DbDataReader
{
    private readonly MySqlDataReader _native;
    private readonly MySqlGraphCommandExecutionObservation _observer;

    private CleanupState _closeState;
    private CleanupState _disposeState;
    private Task? _disposeTask;

    public MySqlGraphNativeReaderView(
        MySqlDataReader native,
        DbDataReader owner,
        MySqlGraphCommandExecutionObservation observer
    )
    {
        _native = native;
        CleanupOwner = owner;
        _observer = observer;
    }

    internal bool CleanupAttempted => _disposeState is not CleanupState.NotStarted;
    internal bool CleanupPending => _disposeState is CleanupState.Pending;
    internal DbDataReader CleanupOwner { get; }

    public override object this[
        int ordinal
    ]
    {
        get
        {
            try
            {
                return _native[ordinal];
            }
            catch (Exception failure)
            {
                _observer.RecordTypedReadFailure(failure);

                throw;
            }
        }
    }

    public override object this[
        string name
    ]
    {
        get
        {
            try
            {
                return _native[name];
            }
            catch (Exception failure)
            {
                _observer.RecordTypedReadFailure(failure);

                throw;
            }
        }
    }

    public override int Depth
    {
        get
        {
            try
            {
                return _native.Depth;
            }
            catch (Exception failure)
            {
                _observer.RecordTypedReadFailure(failure);

                throw;
            }
        }
    }

    public override int FieldCount
    {
        get
        {
            try
            {
                return _native.FieldCount;
            }
            catch (Exception failure)
            {
                _observer.RecordTypedReadFailure(failure);

                throw;
            }
        }
    }

    public override int VisibleFieldCount
    {
        get
        {
            try
            {
                return _native.VisibleFieldCount;
            }
            catch (Exception failure)
            {
                _observer.RecordTypedReadFailure(failure);

                throw;
            }
        }
    }

    public override bool HasRows
    {
        get
        {
            try
            {
                return _native.HasRows;
            }
            catch (Exception failure)
            {
                _observer.RecordTypedReadFailure(failure);

                throw;
            }
        }
    }

    public override bool IsClosed
    {
        get
        {
            try
            {
                return _native.IsClosed;
            }
            catch (Exception failure)
            {
                _observer.RecordTypedReadFailure(failure);

                throw;
            }
        }
    }

    public override int RecordsAffected
    {
        get
        {
            try
            {
                return _native.RecordsAffected;
            }
            catch (Exception failure)
            {
                _observer.RecordTypedReadFailure(failure);

                throw;
            }
        }
    }

    internal async ValueTask<Exception?> AwaitCleanupAsync()
    {
        if (_disposeTask is { } pending)
        {
            try
            {
                await pending.ConfigureAwait(false);
            }
            catch (Exception failure)
            {
                return failure;
            }
        }

        return null;
    }

    public override bool Read()
    {
        try
        {
            return _native.Read();
        }
        catch (Exception failure)
        {
            _observer.RecordTypedReadFailure(failure);

            throw;
        }
    }

    public override async Task<bool> ReadAsync(
        CancellationToken cancellationToken
    )
    {
        try
        {
            return await _native
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception failure)
        {
            _observer.RecordTypedReadFailure(failure);

            throw;
        }
    }

    public override bool NextResult()
    {
        try
        {
            return _native.NextResult();
        }
        catch (Exception failure)
        {
            _observer.RecordTypedReadFailure(failure);

            throw;
        }
    }

    public override async Task<bool> NextResultAsync(
        CancellationToken cancellationToken
    )
    {
        try
        {
            return await _native
                .NextResultAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception failure)
        {
            _observer.RecordTypedReadFailure(failure);

            throw;
        }
    }

    private enum CleanupState : byte { NotStarted, Pending, Completed }
}
