namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphCompactReferenceTests
{
    /// <summary>
    /// Injects independent read/disposal faults while actually releasing the underlying native reader.
    /// </summary>
    private sealed class FaultReader
        : ForwardingDbDataReader
    {
        private readonly Exception? _cleanupFailure;
        private readonly Exception? _readFailure;

        public FaultReader(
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
        public override int Depth => Inner.Depth;
        public override int FieldCount => Inner.FieldCount;
        public override bool HasRows => Inner.HasRows;
        public override bool IsClosed => Inner.IsClosed;
        public override int RecordsAffected => Inner.RecordsAffected;

        public override object this[
            int ordinal
        ] => Inner[ordinal];

        public override object this[
            string name
        ] => Inner[name];

        public override bool GetBoolean(
            int ordinal
        ) => Inner.GetBoolean(ordinal);

        public override byte GetByte(
            int ordinal
        ) => Inner.GetByte(ordinal);

        public override long GetBytes(
            int ordinal,
            long offset,
            byte[]? buffer,
            int start,
            int length
        ) => Inner.GetBytes(ordinal, offset, buffer, start, length);

        public override char GetChar(
            int ordinal
        ) => Inner.GetChar(ordinal);

        public override long GetChars(
            int ordinal,
            long offset,
            char[]? buffer,
            int start,
            int length
        ) => Inner.GetChars(ordinal, offset, buffer, start, length);

        public override string GetDataTypeName(
            int ordinal
        ) => Inner.GetDataTypeName(ordinal);

        public override DateTime GetDateTime(
            int ordinal
        ) => Inner.GetDateTime(ordinal);

        public override decimal GetDecimal(
            int ordinal
        ) => Inner.GetDecimal(ordinal);

        public override double GetDouble(
            int ordinal
        ) => Inner.GetDouble(ordinal);

        public override IEnumerator GetEnumerator() => ((IEnumerable)Inner).GetEnumerator();

        public override Type GetFieldType(
            int ordinal
        ) => Inner.GetFieldType(ordinal);

        public override float GetFloat(
            int ordinal
        ) => Inner.GetFloat(ordinal);

        public override Guid GetGuid(
            int ordinal
        ) => Inner.GetGuid(ordinal);

        public override short GetInt16(
            int ordinal
        ) => Inner.GetInt16(ordinal);

        public override int GetInt32(
            int ordinal
        ) => Inner.GetInt32(ordinal);

        public override long GetInt64(
            int ordinal
        ) => Inner.GetInt64(ordinal);

        public override string GetName(
            int ordinal
        ) => Inner.GetName(ordinal);

        public override int GetOrdinal(
            string name
        ) => Inner.GetOrdinal(name);

        public override string GetString(
            int ordinal
        ) => Inner.GetString(ordinal);

        public override object GetValue(
            int ordinal
        ) => Inner.GetValue(ordinal);

        public override int GetValues(
            object[] values
        ) => Inner.GetValues(values);

        public override bool IsDBNull(
            int ordinal
        ) => Inner.IsDBNull(ordinal);

        public override bool NextResult() => Inner.NextResult();

        public override Task<bool> NextResultAsync(
            CancellationToken cancellationToken
        ) => Inner.NextResultAsync(cancellationToken);

        public override DataTable? GetSchemaTable() => Inner.GetSchemaTable();
        protected override void CloseReader() => Inner.Close();
        protected override Task CloseReaderAsync() => Inner.CloseAsync();

        /// <inheritdoc />
        public override bool Read() => _readFailure is null
            ? Inner.Read()
            : throw _readFailure;

        /// <inheritdoc />
        public override Task<bool> ReadAsync(
            CancellationToken cancellationToken
        ) => _readFailure is null
            ? Inner.ReadAsync(cancellationToken)
            : Task.FromException<bool>(_readFailure);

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
}
