namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Checks scalar input acknowledgement ownership independently of native driver behavior.</summary>
public sealed class GraphMutationInputReaderTests
{
    [Fact]
    public async Task ReadOrdinalAsync_InputReadFailure_KeepsItsIdentityBeforeAnIndependentReaderCleanupFailure()
    {
        // Arrange
        var primary = new IOException("native input read failed");
        var cleanup = new InvalidOperationException("native reader release failed");
        var reader = new FaultingReader(primary, cleanup);

        // Act
        var failure = await Assert.ThrowsAsync<AggregateException>(async ()
            => await GraphRelationalDbMutationInputStage.ReadOrdinalAsync(
                reader,
                TestContext.Current.CancellationToken));

        // Assert
        Assert.Collection(
            failure.InnerExceptions,
            error => Assert.Same(primary, error),
            error => Assert.Same(cleanup, error));

        Assert.Equal(1, reader.Disposals);
        Assert.True(reader.IsClosed);
    }

    private sealed class FaultingReader : DbDataReader
    {
        private readonly Exception _cleanup;

        private readonly DbDataReader _inner = new DataTable().CreateDataReader();
        private readonly Exception _primary;

        public FaultingReader(
            Exception primary,
            Exception cleanup
        )
        {
            _primary = primary;
            _cleanup = cleanup;
        }

        internal int Disposals { get; private set; }

        public override object this[
            int ordinal
        ] => _inner[ordinal];

        public override object this[
            string name
        ] => _inner[name];

        public override int Depth => _inner.Depth;
        public override int FieldCount => _inner.FieldCount;
        public override bool HasRows => _inner.HasRows;
        public override bool IsClosed => _inner.IsClosed;
        public override int RecordsAffected => _inner.RecordsAffected;

        public override Task<bool> ReadAsync(
            CancellationToken cancellationToken
        ) => Task.FromException<bool>(_primary);

        public override async ValueTask DisposeAsync()
        {
            Disposals++;

            // WHY: Release the real backing reader and complete the base lifetime before exposing
            // the separately arranged cleanup failure; neither cleanup owner is skipped.
            try
            {
                // WHY: The faulting reader deliberately closes its synchronous backing owner before exposing its
                // arranged cleanup failure.
                // ReSharper disable once MethodHasAsyncOverload
                _inner.Dispose();
            }
            finally
            {
                await base
                    .DisposeAsync()
                    .ConfigureAwait(false);
            }

            throw _cleanup;
        }

        public override bool GetBoolean(
            int ordinal
        ) => _inner.GetBoolean(ordinal);

        public override byte GetByte(
            int ordinal
        ) => _inner.GetByte(ordinal);

        public override long GetBytes(
            int ordinal,
            long dataOffset,
            byte[]? buffer,
            int bufferOffset,
            int length
        ) => _inner.GetBytes(ordinal, dataOffset, buffer, bufferOffset, length);

        public override char GetChar(
            int ordinal
        ) => _inner.GetChar(ordinal);

        public override long GetChars(
            int ordinal,
            long dataOffset,
            char[]? buffer,
            int bufferOffset,
            int length
        ) => _inner.GetChars(ordinal, dataOffset, buffer, bufferOffset, length);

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

        public override IEnumerator GetEnumerator() => _inner.GetEnumerator();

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
        ) => _inner.GetString(ordinal);

        public override object GetValue(
            int ordinal
        ) => _inner.GetValue(ordinal);

        public override int GetValues(
            object[] values
        ) => _inner.GetValues(values);

        public override bool IsDBNull(
            int ordinal
        ) => _inner.IsDBNull(ordinal);

        public override bool NextResult() => _inner.NextResult();
        public override bool Read() => _inner.Read();
    }
}
