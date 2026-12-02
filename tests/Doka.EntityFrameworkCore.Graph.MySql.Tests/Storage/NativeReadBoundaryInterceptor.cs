namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Changes a host boundary only after the selected real native reader has finished.</summary>
internal sealed class NativeReadBoundaryInterceptor : DbCommandInterceptor
{
    private readonly Action _afterRead;
    private readonly int _minimumFields;
    private readonly bool _requireRows;
    private readonly Func<string, bool> _selected;
    private int _readRows;
    private int _triggered;

    internal NativeReadBoundaryInterceptor(
        Func<string, bool> selected,
        Action afterRead,
        bool requireRows = false,
        int minimumFields = 0
    )
    {
        _selected = selected;
        _afterRead = afterRead;
        _requireRows = requireRows;
        _minimumFields = minimumFields;
    }

    internal bool Triggered => Volatile.Read(ref _triggered) != 0;
    internal int ReadRows => Volatile.Read(ref _readRows);
    internal int MatchedFieldCount { get; private set; }

    public override ValueTask<DbDataReader> ReaderExecutedAsync(
        DbCommand command,
        CommandExecutedEventData eventData,
        DbDataReader result,
        CancellationToken cancellationToken = default
    )
    {
        if (_selected(command.CommandText)
            && !Triggered
            && result.FieldCount >= _minimumFields)
        {
            MatchedFieldCount = result.FieldCount;

            return ValueTask.FromResult<DbDataReader>(
                new BoundaryReader(
                    result,
                    AfterRead,
                    () => Interlocked.Increment(ref _readRows)));
        }

        return ValueTask.FromResult(result);
    }

    private void AfterRead()
    {
        if ((!_requireRows || ReadRows != 0)
            && Interlocked.Exchange(ref _triggered, 1) == 0)
        {
            _afterRead();
        }
    }

    private sealed class BoundaryReader : ForwardingDbDataReader
    {
        private readonly Action _afterRead;
        private readonly DbDataReader _reader;
        private readonly Action _rowRead;

        internal BoundaryReader(
            DbDataReader reader,
            Action afterRead,
            Action rowRead
        )
            : base(reader)
        {
            _reader = reader;
            _afterRead = afterRead;
            _rowRead = rowRead;
        }

        public override object this[
            int ordinal
        ] => _reader[ordinal];

        public override object this[
            string name
        ] => _reader[name];

        public override int Depth => _reader.Depth;
        public override int FieldCount => _reader.FieldCount;
        public override bool HasRows => _reader.HasRows;
        public override bool IsClosed => _reader.IsClosed;
        public override int RecordsAffected => _reader.RecordsAffected;

        public override bool GetBoolean(
            int ordinal
        ) => _reader.GetBoolean(ordinal);

        public override byte GetByte(
            int ordinal
        ) => _reader.GetByte(ordinal);

        public override long GetBytes(
            int ordinal,
            long offset,
            byte[]? buffer,
            int index,
            int length
        ) => _reader.GetBytes(ordinal, offset, buffer, index, length);

        public override char GetChar(
            int ordinal
        ) => _reader.GetChar(ordinal);

        public override long GetChars(
            int ordinal,
            long offset,
            char[]? buffer,
            int index,
            int length
        ) => _reader.GetChars(ordinal, offset, buffer, index, length);

        public override string GetDataTypeName(
            int ordinal
        ) => _reader.GetDataTypeName(ordinal);

        public override DateTime GetDateTime(
            int ordinal
        ) => _reader.GetDateTime(ordinal);

        public override decimal GetDecimal(
            int ordinal
        ) => _reader.GetDecimal(ordinal);

        public override double GetDouble(
            int ordinal
        ) => _reader.GetDouble(ordinal);

        public override IEnumerator GetEnumerator() => _reader.GetEnumerator();

        public override Type GetFieldType(
            int ordinal
        ) => _reader.GetFieldType(ordinal);

        public override float GetFloat(
            int ordinal
        ) => _reader.GetFloat(ordinal);

        public override Guid GetGuid(
            int ordinal
        ) => _reader.GetGuid(ordinal);

        public override short GetInt16(
            int ordinal
        ) => _reader.GetInt16(ordinal);

        public override int GetInt32(
            int ordinal
        ) => _reader.GetInt32(ordinal);

        public override long GetInt64(
            int ordinal
        ) => _reader.GetInt64(ordinal);

        public override string GetName(
            int ordinal
        ) => _reader.GetName(ordinal);

        public override int GetOrdinal(
            string name
        ) => _reader.GetOrdinal(name);

        public override string GetString(
            int ordinal
        ) => _reader.GetString(ordinal);

        public override object GetValue(
            int ordinal
        ) => _reader.GetValue(ordinal);

        public override int GetValues(
            object[] values
        ) => _reader.GetValues(values);

        public override bool IsDBNull(
            int ordinal
        ) => _reader.IsDBNull(ordinal);

        public override bool NextResult() => _reader.NextResult();

        public override bool Read()
        {
            var read = _reader.Read();

            if (read)
            {
                _rowRead();
            }

            return read;
        }

        public override async Task<bool> ReadAsync(
            CancellationToken cancellationToken
        )
        {
            var read = await _reader.ReadAsync(cancellationToken);

            if (read)
            {
                _rowRead();
            }

            return read;
        }

        public override Task<bool> NextResultAsync(
            CancellationToken cancellationToken
        ) => _reader.NextResultAsync(cancellationToken);

        protected override void CloseReader()
        {
            _reader.Close();
            _afterRead();
        }

        protected override void DisposeReader(
            bool disposing
        )
        {
            if (disposing)
            {
                _reader.Dispose();
                _afterRead();
            }
        }

        protected override async ValueTask DisposeReaderAsync()
        {
            await _reader.DisposeAsync();
            _afterRead();
        }

        // WHY: This fixture originally inherited DbDataReader.CloseAsync's synchronous
        // virtual Close dispatch; retaining that path preserves its callback/counter oracle.
        protected override Task CloseReaderAsync() => CloseReaderSynchronouslyAsync();
    }
}
