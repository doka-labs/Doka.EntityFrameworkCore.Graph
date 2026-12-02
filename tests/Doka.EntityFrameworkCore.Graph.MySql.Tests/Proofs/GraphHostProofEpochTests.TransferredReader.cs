namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostProofEpochTests
{
    /// <summary>Disposes its genuine native reader before surfacing one known independent cleanup failure.</summary>
    private sealed class TransferredReader : ForwardingDbDataReader
    {
        public TransferredReader(
            DbDataReader inner
        )
            : base(inner) { }

        internal int DisposeAttempts { get; private set; }

        internal Exception CleanupFailure { get; } =
            new InvalidOperationException("Transferred reader cleanup failed.");

        public override object this[
            int ordinal
        ] => Inner[ordinal];

        public override object this[
            string name
        ] => Inner[name];

        public override int Depth => Inner.Depth;
        public override int FieldCount => Inner.FieldCount;
        public override bool HasRows => Inner.HasRows;
        public override bool IsClosed => Inner.IsClosed;
        public override int RecordsAffected => Inner.RecordsAffected;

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
            int bufferOffset,
            int length
        ) => Inner.GetBytes(ordinal, offset, buffer, bufferOffset, length);

        public override char GetChar(
            int ordinal
        ) => Inner.GetChar(ordinal);

        public override long GetChars(
            int ordinal,
            long offset,
            char[]? buffer,
            int bufferOffset,
            int length
        ) => Inner.GetChars(ordinal, offset, buffer, bufferOffset, length);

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

        public override IEnumerator GetEnumerator() => ((IEnumerable)Inner)
            .GetEnumerator();

        public override Type GetFieldType(
            int ordinal
        ) => Inner.GetFieldType(ordinal);

        public override T GetFieldValue<T>(
            int ordinal
        ) => Inner.GetFieldValue<T>(ordinal);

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
        public override bool Read() => Inner.Read();

        public override Task<bool> ReadAsync(
            CancellationToken cancellationToken
        ) => Inner.ReadAsync(cancellationToken);

        protected override void CloseReader() => Inner.Close();

        protected override void DisposeReader(
            bool disposing
        )
        {
            if (disposing)
            {
                DisposeAttempts++;
                Inner.Dispose();

                throw CleanupFailure;
            }
        }

        protected override async ValueTask DisposeReaderAsync()
        {
            DisposeAttempts++;
            await Inner.DisposeAsync();

            throw CleanupFailure;
        }

        // WHY: This fixture originally inherited DbDataReader.CloseAsync's synchronous
        // virtual Close dispatch; retaining that path preserves its callback/counter oracle.
        protected override Task CloseReaderAsync() => CloseReaderSynchronouslyAsync();
    }
}
