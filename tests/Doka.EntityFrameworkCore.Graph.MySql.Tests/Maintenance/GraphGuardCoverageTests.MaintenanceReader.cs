namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphGuardCoverageTests
{
    /// <summary>Releases a real native reader before exposing an independent cleanup failure.</summary>
    private sealed class MaintenanceReader : ForwardingDbDataReader
    {
        private readonly bool? _boolean;
        private readonly Func<int, bool>? _booleans;
        private readonly Exception? _cleanupFailure;
        private readonly Action? _onRow;
        private readonly Exception? _readFailure;
        private readonly Func<int, string>? _strings;

        public MaintenanceReader(
            DbDataReader inner,
            Exception? readFailure = null,
            Exception? cleanupFailure = null,
            Action? onRow = null,
            bool? boolean = null,
            Func<int, string>? strings = null,
            Func<int, bool>? booleans = null
        )
            : base(inner)
        {
            _readFailure = readFailure;
            _cleanupFailure = cleanupFailure;
            _onRow = onRow;
            _boolean = boolean;
            _strings = strings;
            _booleans = booleans;
        }

        internal bool InnerDisposed { get; private set; }
        internal int ReadCalls { get; private set; }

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
        ) => _booleans?.Invoke(ordinal) ?? _boolean ?? Inner.GetBoolean(ordinal);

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
        ) => Inner.GetBytes(ordinal, offset, buffer, start, length);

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
        ) => Inner.GetChars(ordinal, offset, buffer, start, length);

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
        public override IEnumerator GetEnumerator() => ((IEnumerable)Inner).GetEnumerator();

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
        ) => _strings?.Invoke(ordinal) ?? Inner.GetString(ordinal);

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
        ) => Inner.NextResultAsync(cancellationToken);

        /// <inheritdoc />
        public override DataTable? GetSchemaTable() => Inner.GetSchemaTable();

        /// <inheritdoc />
        protected override void CloseReader() => Inner.Close();

        /// <inheritdoc />
        protected override Task CloseReaderAsync() => Inner.CloseAsync();

        /// <inheritdoc />
        public override bool Read()
        {
            ReadCalls++;

            if (_readFailure is not null)
            {
                throw _readFailure;
            }

            var present = Inner.Read();

            if (present)
            {
                _onRow?.Invoke();
            }

            return present;
        }

        /// <inheritdoc />
        public override async Task<bool> ReadAsync(
            CancellationToken cancellationToken
        )
        {
            ReadCalls++;

            if (_readFailure is not null)
            {
                throw _readFailure;
            }

            var present = await Inner.ReadAsync(cancellationToken);

            if (present)
            {
                _onRow?.Invoke();
            }

            return present;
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
}
