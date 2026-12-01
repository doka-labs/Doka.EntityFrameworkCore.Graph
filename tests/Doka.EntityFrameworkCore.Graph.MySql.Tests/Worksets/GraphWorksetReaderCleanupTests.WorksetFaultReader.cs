namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphWorksetReaderCleanupTests
{
    /// <summary>Retains the actual native reader and releases it before independently failing cleanup.</summary>
    private sealed class WorksetFaultReader
        : ForwardingDbDataReader
    {
        private readonly Exception _cleanup;
        private readonly bool _empty;
        private readonly Exception? _primary;

        public WorksetFaultReader(
            DbDataReader inner,
            Exception? primary,
            Exception cleanup,
            bool empty
        )
            : base(inner)
        {
            _primary = primary;
            _cleanup = cleanup;
            _empty = empty;
        }

        internal bool NativeReadStarted { get; private set; }
        internal bool InnerDisposed { get; private set; }
        internal int DisposalCount { get; private set; }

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
        ) => Inner.NextResultAsync(cancellationToken);

        /// <inheritdoc />
        public override DataTable? GetSchemaTable() => Inner.GetSchemaTable();

        /// <inheritdoc />
        protected override void CloseReader() => Inner.Close();

        /// <inheritdoc />
        protected override Task CloseReaderAsync() => Inner.CloseAsync();

        /// <inheritdoc />
        public override bool Read() => throw new InvalidOperationException(
            "The native workset must read asynchronously.");

        /// <inheritdoc />
        public override async Task<bool> ReadAsync(
            CancellationToken cancellationToken
        )
        {
            var available = await Inner.ReadAsync(cancellationToken);
            NativeReadStarted = true;

            if (_primary is not null)
            {
                throw _primary;
            }

            return !_empty && available;
        }

        /// <inheritdoc />
        protected override async ValueTask DisposeReaderAsync()
        {
            DisposalCount++;

            // WHY: The independent test failure must not leak the real reader or prevent native liveness checks.
            await Inner.DisposeAsync();
            InnerDisposed = true;

            throw _cleanup;
        }
    }
}
