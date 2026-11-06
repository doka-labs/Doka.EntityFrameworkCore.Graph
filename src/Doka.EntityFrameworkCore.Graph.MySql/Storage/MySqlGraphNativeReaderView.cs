using System.Collections;
using System.IO;

namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Reads only the original native result while retaining a returned Host cleanup owner.</summary>
internal sealed class MySqlGraphNativeReaderView : DbDataReader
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

    public override bool GetBoolean(
        int ordinal
    )
    {
        try
        {
            return _native.GetBoolean(ordinal);
        }
        catch (Exception failure)
        {
            _observer.RecordTypedReadFailure(failure);

            throw;
        }
    }

    public override byte GetByte(
        int ordinal
    )
    {
        try
        {
            return _native.GetByte(ordinal);
        }
        catch (Exception failure)
        {
            _observer.RecordTypedReadFailure(failure);

            throw;
        }
    }

    public override long GetBytes(
        int ordinal,
        long offset,
        byte[]? buffer,
        int index,
        int length
    )
    {
        try
        {
            return _native.GetBytes(ordinal, offset, buffer, index, length);
        }
        catch (Exception failure)
        {
            _observer.RecordTypedReadFailure(failure);

            throw;
        }
    }

    public override char GetChar(
        int ordinal
    )
    {
        try
        {
            return _native.GetChar(ordinal);
        }
        catch (Exception failure)
        {
            _observer.RecordTypedReadFailure(failure);

            throw;
        }
    }

    public override long GetChars(
        int ordinal,
        long offset,
        char[]? buffer,
        int index,
        int length
    )
    {
        try
        {
            return _native.GetChars(ordinal, offset, buffer, index, length);
        }
        catch (Exception failure)
        {
            _observer.RecordTypedReadFailure(failure);

            throw;
        }
    }

    public override string GetDataTypeName(
        int ordinal
    )
    {
        try
        {
            return _native.GetDataTypeName(ordinal);
        }
        catch (Exception failure)
        {
            _observer.RecordTypedReadFailure(failure);

            throw;
        }
    }

    public override DateTime GetDateTime(
        int ordinal
    )
    {
        try
        {
            return _native.GetDateTime(ordinal);
        }
        catch (Exception failure)
        {
            _observer.RecordTypedReadFailure(failure);

            throw;
        }
    }

    public override decimal GetDecimal(
        int ordinal
    )
    {
        try
        {
            return _native.GetDecimal(ordinal);
        }
        catch (Exception failure)
        {
            _observer.RecordTypedReadFailure(failure);

            throw;
        }
    }

    public override double GetDouble(
        int ordinal
    )
    {
        try
        {
            return _native.GetDouble(ordinal);
        }
        catch (Exception failure)
        {
            _observer.RecordTypedReadFailure(failure);

            throw;
        }
    }

    public override IEnumerator GetEnumerator()
    {
        try
        {
            return _native
                .GetEnumerator();
        }
        catch (Exception failure)
        {
            _observer.RecordTypedReadFailure(failure);

            throw;
        }
    }

    public override Type GetFieldType(
        int ordinal
    )
    {
        try
        {
            return _native.GetFieldType(ordinal);
        }
        catch (Exception failure)
        {
            _observer.RecordTypedReadFailure(failure);

            throw;
        }
    }

    public override T GetFieldValue<T>(
        int ordinal
    )
    {
        try
        {
            return _native.GetFieldValue<T>(ordinal);
        }
        catch (Exception failure)
        {
            _observer.RecordTypedReadFailure(failure);

            throw;
        }
    }

    public override async Task<T> GetFieldValueAsync<T>(
        int ordinal,
        CancellationToken cancellationToken
    )
    {
        try
        {
            return await _native
                .GetFieldValueAsync<T>(ordinal, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception failure)
        {
            _observer.RecordTypedReadFailure(failure);

            throw;
        }
    }

    public override float GetFloat(
        int ordinal
    )
    {
        try
        {
            return _native.GetFloat(ordinal);
        }
        catch (Exception failure)
        {
            _observer.RecordTypedReadFailure(failure);

            throw;
        }
    }

    public override Guid GetGuid(
        int ordinal
    )
    {
        try
        {
            return _native.GetGuid(ordinal);
        }
        catch (Exception failure)
        {
            _observer.RecordTypedReadFailure(failure);

            throw;
        }
    }

    public override short GetInt16(
        int ordinal
    )
    {
        try
        {
            return _native.GetInt16(ordinal);
        }
        catch (Exception failure)
        {
            _observer.RecordTypedReadFailure(failure);

            throw;
        }
    }

    public override int GetInt32(
        int ordinal
    )
    {
        try
        {
            return _native.GetInt32(ordinal);
        }
        catch (Exception failure)
        {
            _observer.RecordTypedReadFailure(failure);

            throw;
        }
    }

    public override long GetInt64(
        int ordinal
    )
    {
        try
        {
            return _native.GetInt64(ordinal);
        }
        catch (Exception failure)
        {
            _observer.RecordTypedReadFailure(failure);

            throw;
        }
    }

    public override string GetName(
        int ordinal
    )
    {
        try
        {
            return _native.GetName(ordinal);
        }
        catch (Exception failure)
        {
            _observer.RecordTypedReadFailure(failure);

            throw;
        }
    }

    public override int GetOrdinal(
        string name
    )
    {
        try
        {
            return _native.GetOrdinal(name);
        }
        catch (Exception failure)
        {
            _observer.RecordTypedReadFailure(failure);

            throw;
        }
    }

    public override string GetString(
        int ordinal
    )
    {
        try
        {
            return _native.GetString(ordinal);
        }
        catch (Exception failure)
        {
            _observer.RecordTypedReadFailure(failure);

            throw;
        }
    }

    public override object GetValue(
        int ordinal
    )
    {
        try
        {
            return _native.GetValue(ordinal);
        }
        catch (Exception failure)
        {
            _observer.RecordTypedReadFailure(failure);

            throw;
        }
    }

    public override int GetValues(
        object[] values
    )
    {
        try
        {
            return _native.GetValues(values);
        }
        catch (Exception failure)
        {
            _observer.RecordTypedReadFailure(failure);

            throw;
        }
    }

    public override Type GetProviderSpecificFieldType(
        int ordinal
    )
    {
        try
        {
            return _native.GetProviderSpecificFieldType(ordinal);
        }
        catch (Exception failure)
        {
            _observer.RecordTypedReadFailure(failure);

            throw;
        }
    }

    public override object GetProviderSpecificValue(
        int ordinal
    )
    {
        try
        {
            return _native.GetProviderSpecificValue(ordinal);
        }
        catch (Exception failure)
        {
            _observer.RecordTypedReadFailure(failure);

            throw;
        }
    }

    public override int GetProviderSpecificValues(
        object[] values
    )
    {
        try
        {
            return _native.GetProviderSpecificValues(values);
        }
        catch (Exception failure)
        {
            _observer.RecordTypedReadFailure(failure);

            throw;
        }
    }

    public override DataTable? GetSchemaTable()
    {
        try
        {
            return _native.GetSchemaTable();
        }
        catch (Exception failure)
        {
            _observer.RecordTypedReadFailure(failure);

            throw;
        }
    }

    public override Stream GetStream(
        int ordinal
    )
    {
        try
        {
            return _native.GetStream(ordinal);
        }
        catch (Exception failure)
        {
            _observer.RecordTypedReadFailure(failure);

            throw;
        }
    }

    public override TextReader GetTextReader(
        int ordinal
    )
    {
        try
        {
            return _native.GetTextReader(ordinal);
        }
        catch (Exception failure)
        {
            _observer.RecordTypedReadFailure(failure);

            throw;
        }
    }

    public override bool IsDBNull(
        int ordinal
    )
    {
        try
        {
            return _native.IsDBNull(ordinal);
        }
        catch (Exception failure)
        {
            _observer.RecordTypedReadFailure(failure);

            throw;
        }
    }

    public override async Task<bool> IsDBNullAsync(
        int ordinal,
        CancellationToken cancellationToken
    )
    {
        try
        {
            return await _native
                .IsDBNullAsync(ordinal, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception failure)
        {
            _observer.RecordTypedReadFailure(failure);

            throw;
        }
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

    public override void Close()
    {
        if (!BeginClose())
        {
            return;
        }

        try
        {
            CleanupOwner.Close();
            _closeState = CleanupState.Completed;
        }
        catch (Exception failure)
        {
            FailedClose(failure);
        }
    }

    public override Task CloseAsync() => BeginClose()
        ? CloseCoreAsync()
        : Task.CompletedTask;

    private bool BeginClose()
    {
        // WHY: DbDataReader base disposal invokes virtual Close after this owner already disposed both readers.
        if (_disposeState is not CleanupState.NotStarted)
        {
            return false;
        }

        if (_closeState is CleanupState.Pending)
        {
            throw new InvalidOperationException("Await the serialized native reader close.");
        }

        if (_closeState is CleanupState.Completed)
        {
            return false;
        }

        _closeState = CleanupState.Pending;

        return true;
    }

    private async Task CloseCoreAsync()
    {
        try
        {
            await CleanupOwner
                .CloseAsync()
                .ConfigureAwait(false);

            _closeState = CleanupState.Completed;
        }
        catch (Exception failure)
        {
            FailedClose(failure);
        }
    }

    private void FailedClose(
        Exception failure
    )
    {
        _closeState = CleanupState.Completed;
        Capture(failure);

        if (!_observer.TypedCleanupStarted)
        {
            _observer.ThrowRecordedTypedFailure();
        }
    }

    protected override void Dispose(
        bool disposing
    )
    {
        var dispose = disposing && BeginDispose();

        try
        {
            if (!dispose)
            {
                return;
            }

            Capture(GraphReadCleanup.Capture(CleanupOwner, null));

            if (!_native.IsClosed)
            {
                Capture(GraphReadCleanup.Capture(_native, null));
            }

            EndDispose();
        }
        finally
        {
            base.Dispose(disposing);
        }
    }

    public override async ValueTask DisposeAsync()
    {
        var dispose = BeginDispose();

        try
        {
            if (!dispose)
            {
                return;
            }

            _disposeTask = DisposeCoreAsync();
            await _disposeTask.ConfigureAwait(false);
        }
        finally
        {
            // WHY: Completed ownership makes the framework's synchronous virtual Dispose/Close path a no-op.
            await base
                .DisposeAsync()
                .ConfigureAwait(false);
        }
    }

    private bool BeginDispose()
    {
        if (_disposeState is CleanupState.Pending)
        {
            throw new InvalidOperationException("Await the serialized native reader disposal.");
        }

        if (_disposeState is CleanupState.Completed)
        {
            return false;
        }

        _disposeState = CleanupState.Pending;

        return true;
    }

    private async Task DisposeCoreAsync()
    {
        Capture(
            await GraphReadCleanup
                .CaptureAsync(CleanupOwner, null)
                .ConfigureAwait(false));

        if (!_native.IsClosed)
        {
            Capture(
                await GraphReadCleanup
                    .CaptureAsync(_native, null)
                    .ConfigureAwait(false));
        }

        EndDispose();
    }

    private void Capture(
        Exception? failure
    )
    {
        if (failure is null)
        {
            return;
        }

        // WHY: EF skips its command and connection-reference cleanup when reader disposal throws.
        // The same producer publishes these ordered failures before any shaped rows can escape.
        _observer.RecordTypedCleanup(failure);
    }

    private void EndDispose()
    {
        _disposeState = CleanupState.Completed;

        if (!_observer.TypedCleanupStarted)
        {
            _observer.ThrowRecordedTypedFailure();
        }
    }

    private enum CleanupState : byte { NotStarted, Pending, Completed }
}
