namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativePhysicalSourceTests
{
    private sealed class PhysicalReader : DbDataReader
    {
        private readonly Exception? _disposalFailure;
        private readonly DbDataReader _inner;
        private readonly PhysicalReadObservation _observation;

        public PhysicalReader(
            DbDataReader inner,
            Exception? disposalFailure,
            PhysicalReadObservation observation
        )
        {
            _inner = inner;
            _disposalFailure = disposalFailure;
            _observation = observation;
        }

        public override int Depth => _inner.Depth;
        public override int FieldCount => _inner.FieldCount;
        public override bool HasRows => _inner.HasRows;
        public override bool IsClosed => _inner.IsClosed;
        public override int RecordsAffected => _inner.RecordsAffected;

        public override object this[
            int ordinal
        ] => throw new InvalidOperationException("Fabricated wrapper value.");

        public override object this[
            string name
        ] => throw new InvalidOperationException("Fabricated wrapper value.");

        public override bool Read()
        {
            _observation.ReadCalls++;

            throw new InvalidOperationException("A Host wrapper cannot supply physical row values.");
        }

        public override Task<bool> ReadAsync(
            CancellationToken cancellationToken
        )
        {
            _observation.ReadCalls++;

            throw new InvalidOperationException("A Host wrapper cannot supply physical row values.");
        }

        public override bool NextResult() => _inner.NextResult();

        public override bool GetBoolean(
            int ordinal
        ) => throw new InvalidOperationException("Fabricated wrapper value.");

        public override byte GetByte(
            int ordinal
        ) => _inner.GetByte(ordinal);

        public override long GetBytes(
            int ordinal,
            long offset,
            byte[]? buffer,
            int bufferOffset,
            int length
        ) => _inner.GetBytes(ordinal, offset, buffer, bufferOffset, length);

        public override char GetChar(
            int ordinal
        ) => _inner.GetChar(ordinal);

        public override long GetChars(
            int ordinal,
            long offset,
            char[]? buffer,
            int bufferOffset,
            int length
        ) => _inner.GetChars(ordinal, offset, buffer, bufferOffset, length);

        public override string GetDataTypeName(
            int ordinal
        ) => _inner.GetDataTypeName(ordinal);

        public override DateTime GetDateTime(
            int ordinal
        ) => _inner.GetDateTime(ordinal);

        public override decimal GetDecimal(
            int ordinal
        ) => _inner.GetDecimal(ordinal);

        public override double GetDouble(
            int ordinal
        ) => _inner.GetDouble(ordinal);

        public override Type GetFieldType(
            int ordinal
        ) => _inner.GetFieldType(ordinal);

        public override float GetFloat(
            int ordinal
        ) => _inner.GetFloat(ordinal);

        public override Guid GetGuid(
            int ordinal
        ) => _inner.GetGuid(ordinal);

        public override short GetInt16(
            int ordinal
        ) => _inner.GetInt16(ordinal);

        public override int GetInt32(
            int ordinal
        ) => _inner.GetInt32(ordinal);

        public override long GetInt64(
            int ordinal
        ) => _inner.GetInt64(ordinal);

        public override string GetName(
            int ordinal
        ) => _inner.GetName(ordinal);

        public override int GetOrdinal(
            string name
        ) => _inner.GetOrdinal(name);

        public override string GetString(
            int ordinal
        ) => throw new InvalidOperationException("Fabricated wrapper value.");

        public override object GetValue(
            int ordinal
        ) => throw new InvalidOperationException("Fabricated wrapper value.");

        public override int GetValues(
            object[] values
        ) => throw new InvalidOperationException("Fabricated wrapper value.");

        public override bool IsDBNull(
            int ordinal
        ) => _inner.IsDBNull(ordinal);

        public override IEnumerator GetEnumerator() => ((IEnumerable)_inner).GetEnumerator();

        public override async ValueTask DisposeAsync()
        {
            try
            {
                _observation.Disposed = true;
                await _inner.DisposeAsync();

                if (_disposalFailure is not null)
                {
                    throw _disposalFailure;
                }
            }
            finally
            {
                await base.DisposeAsync();
            }
        }
    }
}
