using System.Collections;

namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Forwards ordinary reader members while derived native fault fixtures own explicit failures.</summary>
internal abstract class ForwardingDbDataReader : DbDataReader
{
    private bool _completingBaseDisposal;

    /// <summary>Retains the real reader once without adding disposal or fault policy.</summary>
    protected ForwardingDbDataReader(
        DbDataReader inner
    )
    {
        Inner = inner;
    }

    /// <summary>Gets the real reader used by both ordinary forwarding and explicit owned fault methods.</summary>
    protected DbDataReader Inner { get; }

    /// <inheritdoc />
    public override int Depth => Inner.Depth;

    /// <inheritdoc />
    public override int FieldCount => Inner.FieldCount;

    /// <inheritdoc />
    public override bool HasRows => Inner.HasRows;

    /// <inheritdoc />
    public override bool IsClosed => Inner.IsClosed;

    /// <inheritdoc />
    public override int RecordsAffected => Inner.RecordsAffected;

    /// <inheritdoc />
    public override object this[
        int ordinal
    ] => Inner[ordinal];

    /// <inheritdoc />
    public override object this[
        string name
    ] => Inner[name];

    /// <inheritdoc />
    public override bool GetBoolean(
        int ordinal
    ) => Inner.GetBoolean(ordinal);

    /// <inheritdoc />
    public override byte GetByte(
        int ordinal
    ) => Inner.GetByte(ordinal);

    /// <inheritdoc />
    public override long GetBytes(
        int ordinal,
        long offset,
        byte[]? buffer,
        int start,
        int length
    ) =>
        Inner.GetBytes(ordinal, offset, buffer, start, length);

    /// <inheritdoc />
    public override char GetChar(
        int ordinal
    ) => Inner.GetChar(ordinal);

    /// <inheritdoc />
    public override long GetChars(
        int ordinal,
        long offset,
        char[]? buffer,
        int start,
        int length
    ) =>
        Inner.GetChars(ordinal, offset, buffer, start, length);

    /// <inheritdoc />
    public override string GetDataTypeName(
        int ordinal
    ) => Inner.GetDataTypeName(ordinal);

    /// <inheritdoc />
    public override DateTime GetDateTime(
        int ordinal
    ) => Inner.GetDateTime(ordinal);

    /// <inheritdoc />
    public override decimal GetDecimal(
        int ordinal
    ) => Inner.GetDecimal(ordinal);

    /// <inheritdoc />
    public override double GetDouble(
        int ordinal
    ) => Inner.GetDouble(ordinal);

    /// <inheritdoc />
    public override IEnumerator GetEnumerator() =>
        ((IEnumerable)Inner).GetEnumerator();

    /// <inheritdoc />
    public override Type GetFieldType(
        int ordinal
    ) => Inner.GetFieldType(ordinal);

    /// <inheritdoc />
    public override float GetFloat(
        int ordinal
    ) => Inner.GetFloat(ordinal);

    /// <inheritdoc />
    public override Guid GetGuid(
        int ordinal
    ) => Inner.GetGuid(ordinal);

    /// <inheritdoc />
    public override short GetInt16(
        int ordinal
    ) => Inner.GetInt16(ordinal);

    /// <inheritdoc />
    public override int GetInt32(
        int ordinal
    ) => Inner.GetInt32(ordinal);

    /// <inheritdoc />
    public override long GetInt64(
        int ordinal
    ) => Inner.GetInt64(ordinal);

    /// <inheritdoc />
    public override string GetName(
        int ordinal
    ) => Inner.GetName(ordinal);

    /// <inheritdoc />
    public override int GetOrdinal(
        string name
    ) => Inner.GetOrdinal(name);

    /// <inheritdoc />
    public override string GetString(
        int ordinal
    ) => Inner.GetString(ordinal);

    /// <inheritdoc />
    public override object GetValue(
        int ordinal
    ) => Inner.GetValue(ordinal);

    /// <inheritdoc />
    public override int GetValues(
        object[] values
    ) => Inner.GetValues(values);

    /// <inheritdoc />
    public override bool IsDBNull(
        int ordinal
    ) => Inner.IsDBNull(ordinal);

    /// <inheritdoc />
    public override bool NextResult() => Inner.NextResult();

    /// <inheritdoc />
    public override Task<bool> NextResultAsync(
        CancellationToken cancellationToken
    ) =>
        Inner.NextResultAsync(cancellationToken);

    /// <inheritdoc />
    public override DataTable? GetSchemaTable() => Inner.GetSchemaTable();

    /// <inheritdoc />
    public sealed override void Close()
    {
        if (!_completingBaseDisposal)
        {
            CloseReader();
        }
    }

    /// <inheritdoc />
    public sealed override Task CloseAsync() => _completingBaseDisposal
        ? Task.CompletedTask
        : CloseReaderAsync();

    /// <inheritdoc />
    public override bool Read() => Inner.Read();

    /// <inheritdoc />
    public override Task<bool> ReadAsync(
        CancellationToken cancellationToken
    ) => Inner.ReadAsync(cancellationToken);

    /// <summary>Forwards an explicit close independently of framework disposal completion.</summary>
    protected virtual void CloseReader() => Inner.Close();

    /// <summary>Forwards the existing asynchronous close transport.</summary>
    protected virtual Task CloseReaderAsync() => Inner.CloseAsync();

    /// <summary>Retains the framework's synchronous virtual-close bridge and faulted-task behavior.</summary>
    protected Task CloseReaderSynchronouslyAsync()
    {
        try
        {
            CloseReader();

            return Task.CompletedTask;
        }
        catch (Exception failure)
        {
            return Task.FromException(failure);
        }
    }

    /// <summary>Retains DbDataReader's synchronous default disposal through virtual close.</summary>
    protected virtual void DisposeReader(
        bool disposing
    )
    {
        if (disposing)
        {
            CloseReader();
        }
    }

    /// <summary>Retains DbDataReader's default async disposal when a fixture supplies no owned async hook.</summary>
    protected virtual ValueTask DisposeReaderAsync()
    {
        DisposeReader(true);

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    protected sealed override void Dispose(
        bool disposing
    )
    {
        try
        {
            if (!_completingBaseDisposal)
            {
                DisposeReader(disposing);
            }
        }
        finally
        {
            var previous = _completingBaseDisposal;
            _completingBaseDisposal = true;

            try
            {
                // WHY: Framework Dispose may dispatch virtual Close. The owned fixture hook
                // already performed its intended IO/counters/fault, so base completion cannot repeat it.
                base.Dispose(disposing);
            }
            finally
            {
                _completingBaseDisposal = previous;
            }
        }
    }

    /// <inheritdoc />
    public sealed override async ValueTask DisposeAsync()
    {
        try
        {
            await DisposeReaderAsync();
        }
        finally
        {
            var previous = _completingBaseDisposal;
            _completingBaseDisposal = true;

            try
            {
                await base.DisposeAsync();
            }
            finally
            {
                _completingBaseDisposal = previous;
            }
        }
    }
}
