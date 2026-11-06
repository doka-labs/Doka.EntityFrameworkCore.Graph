using System.Collections;
using System.Diagnostics.CodeAnalysis;
using Microsoft.Data.Sqlite;

namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Checks Host timeout propagation and cancellation-independent completion without wallclock waits.</summary>
public sealed class GraphCleanupTimeoutContractTests
{
    /// <summary>Uses a deterministic native-command double; this is not native-provider qualification.</summary>
    [Theory]
    [InlineData(null, false)]
    [InlineData(0, false)]
    [InlineData(67, false)]
    [InlineData(null, true)]
    [InlineData(0, true)]
    [InlineData(67, true)]
    public async Task AcknowledgedCompletionUsesHostCommandsWithoutAnAddedCleanupDeadline(
        int? configuredTimeout,
        bool cancelAfterDispatch
    )
    {
        // Arrange
        using var forward = new CancellationTokenSource();
        await using var connection = new RecordingConnection();
        await using var services = new ServiceCollection()
            .AddEntityFrameworkSqlite()
            .BuildServiceProvider();

        var options = new DbContextOptionsBuilder()
            .UseSqlite(connection)
            .UseInternalServiceProvider(services)
            .Options;

        await using var context = new DbContext(options);
        context.Database.SetCommandTimeout(configuredTimeout);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), forward.Token);
        await using var session = new RecordingSession(context, execution);
        connection.AfterWrite = cancelAfterDispatch
            ? forward.Cancel
            : null;

        var cardinality = new GraphRelationalWorkspaceCardinality("COUNT", long.MaxValue, 3L, false);
        long? published = null;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
            await GraphRelationalWorkspaceCommand.ExecuteCountedAsync(
                session,
                execution,
                "DELETE",
                [],
                cardinality,
                changed => published = changed,
                forward.Token));

        // Assert
        if (cancelAfterDispatch)
        {
            Assert.Equal(
                forward.Token,
                Assert.IsAssignableFrom<OperationCanceledException>(failure)
                    .CancellationToken);
        }
        else
        {
            Assert.Null(failure);
        }

        Assert.Equal(3L, published);
        Assert.Equal(0L, connection.Rows);
        Assert.Equal(3, connection.CommandTimeouts.Count);
        Assert.All(
            connection.CommandTimeouts,
            timeout => Assert.Equal(configuredTimeout ?? RecordingConnection.NativeDefaultTimeout, timeout));

        Assert.Equal(2, connection.CompletionTokens.Count);
        Assert.All(connection.CompletionTokens, token => Assert.False(token.CanBeCanceled));
    }

    private sealed class RecordingSession
        : GraphRelationalReadSession
    {
        public RecordingSession(
            DbContext context,
            GraphExecutionScope execution
        )
        {
            Context = context;
            Execution = execution;
        }

        internal override DbContext Context { get; }

        internal override GraphExecutionScope Execution { get; }

        internal override void Validate(
            GraphExecutionScope current,
            CancellationToken cancellationToken
        )
        {
            if (!ReferenceEquals(current, Execution))
            {
                throw new InvalidOperationException("The command changed its execution owner.");
            }

            Execution.Checkpoint(cancellationToken);
        }

        internal override void ValidateCleanup(
            CancellationToken cancellationToken
        ) =>
            cancellationToken.ThrowIfCancellationRequested();

        internal override ValueTask<GraphNativeValueFacts> QualifyWorkspaceCoordinateAsync(
            GraphModelDescriptor definition,
            GraphKeyComponentDescriptor component,
            CancellationToken cancellationToken,
            IProperty? installedColumn = null
        ) => throw new NotSupportedException("The timeout unit contract cannot qualify native column facts.");

        internal override ValueTask RequireReadViewAsync(
            IReadOnlyList<IEntityType> consumedEntities,
            CancellationToken cancellationToken
        ) => ValueTask.CompletedTask;

        public override ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class RecordingConnection : DbConnection
    {
        internal const int NativeDefaultTimeout = 137;
        internal List<int> CommandTimeouts { get; } = [];
        internal List<CancellationToken> CompletionTokens { get; } = [];
        internal long Rows { get; set; } = 3;
        internal Action? AfterWrite { get; set; }

        [AllowNull]
        public override string ConnectionString { get; set; } = "Data Source=timeout-contract";

        public override string Database => "timeout-contract";
        public override string DataSource => "timeout-contract";
        public override string ServerVersion => "1";
        public override ConnectionState State => ConnectionState.Open;

        public override void ChangeDatabase(
            string databaseName
        ) => throw new NotSupportedException();

        public override void Close() { }
        public override void Open() { }

        protected override DbTransaction BeginDbTransaction(
            IsolationLevel isolationLevel
        ) =>
            throw new NotSupportedException();

        protected override DbCommand CreateDbCommand() => new RecordingCommand(this);
    }

    private sealed class RecordingCommand : DbCommand
    {
        private readonly RecordingConnection _connection;

        private readonly SqliteCommand _parameters = new();

        public RecordingCommand(
            RecordingConnection connection
        )
        {
            _connection = connection;
            DbConnection = connection;
        }

        [AllowNull]
        public override string CommandText { get; set; } = "";

        public override int CommandTimeout { get; set; } = RecordingConnection.NativeDefaultTimeout;
        public override CommandType CommandType { get; set; } = CommandType.Text;
        public override bool DesignTimeVisible { get; set; }
        public override UpdateRowSource UpdatedRowSource { get; set; }
        protected override DbConnection? DbConnection { get; set; }
        protected override DbTransaction? DbTransaction { get; set; }
        protected override DbParameterCollection DbParameterCollection => _parameters.Parameters;
        public override void Cancel() => throw new NotSupportedException();
        public override void Prepare() => throw new NotSupportedException();
        public override int ExecuteNonQuery() => throw new NotSupportedException();
        public override object ExecuteScalar() => throw new NotSupportedException();
        protected override DbParameter CreateDbParameter() => _parameters.CreateParameter();

        protected override DbDataReader ExecuteDbDataReader(
            CommandBehavior behavior
        )
        {
            _connection.CommandTimeouts.Add(CommandTimeout);

            if (CommandText is "COUNT")
            {
                return new RecordingReader(_connection.Rows, null);
            }

            if (CommandText is not "DELETE")
            {
                throw new InvalidOperationException("The timeout contract dispatched unexpected SQL.");
            }

            _connection.Rows = 0;
            _connection.AfterWrite?.Invoke();

            return new RecordingReader(null, _connection.CompletionTokens);
        }

        protected override void Dispose(
            bool disposing
        )
        {
            if (disposing)
            {
                _parameters.Dispose();
            }

            base.Dispose(disposing);
        }
    }

    /// <summary>Records real API tokens while supplying only the scalar/empty result shapes being tested.</summary>
    private sealed class RecordingReader : DbDataReader
    {
        private readonly List<CancellationToken>? _completionTokens;
        private readonly long? _count;

        private bool _closed;
        private bool _read;

        public RecordingReader(
            long? count,
            List<CancellationToken>? completionTokens
        )
        {
            _count = count;
            _completionTokens = completionTokens;
        }

        public override int FieldCount => _count.HasValue
            ? 1
            : 0;

        public override bool HasRows => _count.HasValue;
        public override bool IsClosed => _closed;
        public override int RecordsAffected => throw new NotSupportedException();
        public override int Depth => 0;

        public override object this[
            int ordinal
        ] => GetValue(ordinal);

        public override object this[
            string name
        ] => GetValue(GetOrdinal(name));

        public override bool NextResult() => false;

        public override bool Read()
        {
            var next = _count.HasValue && !_read;
            _read = true;

            return next;
        }

        public override Task<bool> ReadAsync(
            CancellationToken cancellationToken
        )
        {
            _completionTokens?.Add(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();

            return Task.FromResult(Read());
        }

        public override Task<bool> NextResultAsync(
            CancellationToken cancellationToken
        )
        {
            _completionTokens?.Add(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();

            return Task.FromResult(false);
        }

        public override bool IsDBNull(
            int ordinal
        ) => false;

        public override object GetValue(
            int ordinal
        ) => _count
            ?? throw new InvalidOperationException("The count reader has no current value.");

        public override int GetValues(
            object[] values
        )
        {
            values[0] = GetValue(0);

            return 1;
        }

        public override string GetName(
            int ordinal
        ) => "Count";

        public override int GetOrdinal(
            string name
        ) => name is "Count"
            ? 0
            : throw new ArgumentException("The count reader has no such column.", nameof(name));

        public override Type GetFieldType(
            int ordinal
        ) => typeof(long);

        public override string GetDataTypeName(
            int ordinal
        ) => nameof(Int64);

        public override long GetInt64(
            int ordinal
        ) => (long)GetValue(ordinal);

        public override IEnumerator GetEnumerator() => Array
            .Empty<object>()
            .GetEnumerator();

        public override bool GetBoolean(
            int ordinal
        ) => throw new NotSupportedException();

        public override byte GetByte(
            int ordinal
        ) => throw new NotSupportedException();

        public override char GetChar(
            int ordinal
        ) => throw new NotSupportedException();

        public override DateTime GetDateTime(
            int ordinal
        ) => throw new NotSupportedException();

        public override decimal GetDecimal(
            int ordinal
        ) => throw new NotSupportedException();

        public override double GetDouble(
            int ordinal
        ) => throw new NotSupportedException();

        public override float GetFloat(
            int ordinal
        ) => throw new NotSupportedException();

        public override Guid GetGuid(
            int ordinal
        ) => throw new NotSupportedException();

        public override short GetInt16(
            int ordinal
        ) => throw new NotSupportedException();

        public override int GetInt32(
            int ordinal
        ) => throw new NotSupportedException();

        public override string GetString(
            int ordinal
        ) => throw new NotSupportedException();

        public override long GetBytes(
            int ordinal,
            long dataOffset,
            byte[]? buffer,
            int bufferOffset,
            int length
        ) =>
            throw new NotSupportedException();

        public override long GetChars(
            int ordinal,
            long dataOffset,
            char[]? buffer,
            int bufferOffset,
            int length
        ) =>
            throw new NotSupportedException();

        protected override void Dispose(
            bool disposing
        )
        {
            _closed = true;

            base.Dispose(disposing);
        }
    }
}
