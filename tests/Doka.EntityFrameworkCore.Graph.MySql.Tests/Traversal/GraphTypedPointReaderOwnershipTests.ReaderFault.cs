namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphTypedPointReaderOwnershipTests
{
    private sealed class ReaderFault : DbCommandInterceptor
    {
        private readonly CancellationTokenSource _operation;
        private readonly string _schedule;

        public ReaderFault(
            string schedule,
            CancellationTokenSource operation
        )
        {
            _schedule = schedule;
            _operation = operation;
        }

        internal bool Armed { get; set; }
        internal int ExecutingCount { get; private set; }
        internal int ExecutedCount { get; private set; }
        internal int MutationCount { get; private set; }
        internal bool SameMutableValue { get; private set; }
        internal byte[]? BytesBeforeMutation { get; private set; }
        internal byte[]? BytesAfterMutation { get; private set; }
        internal long? BodyValue { get; set; }
        internal MySqlDataReader? NativeReader { get; private set; }
        internal DbDataReader? Reader { get; private set; }
        internal string? NativeHeader { get; private set; }
        internal DbDataReader? ClosingReader { get; private set; }
        internal DbDataReader? DisposingReader { get; private set; }
        internal Exception Primary { get; } = new InvalidOperationException("Typed client projection failed.");
        internal Exception CloseFailure { get; } = new IOException("Independent Host reader close failed.");
        internal Exception DisposeFailure { get; } = new IOException("Independent Host reader disposal failed.");

        public override DbCommand CommandCreated(
            CommandEndEventData eventData,
            DbCommand result
        )
        {
            if (Armed
                && _schedule is "created-parameter"
                && eventData.CommandSource is CommandSource.LinqQuery)
            {
                var parameter = result.CreateParameter();
                parameter.ParameterName = "@host_added";
                parameter.Value = 1;
                result.Parameters.Add(parameter);
            }

            return result;
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (!Matches(command, eventData.CommandSource))
            {
                return ValueTask.FromResult(result);
            }

            ExecutingCount++;

            if (_schedule is "redirect" or "binary-in-place")
            {
                // WHY: Inspect the existing native parameters without changing collection membership.
                for (var parameterIndex = 0; parameterIndex < command.Parameters.Count; parameterIndex++)
                {
                    var parameter = command.Parameters[parameterIndex];
                    if (!parameter
                        .ParameterName
                        .TrimStart('@')
                        .StartsWith(
                            "doka_point_0_",
                            StringComparison.Ordinal))
                    {
                        continue;
                    }

                    if (_schedule is "binary-in-place")
                    {
                        var bytes = Assert.IsType<byte[]>(parameter.Value);

                        // WHY: Keep this eager materialization explicit instead of using a spread.
                        // ReSharper disable once UseCollectionExpression
                        BytesBeforeMutation = bytes.ToArray();
                        bytes[0] = 2;
                        SameMutableValue = ReferenceEquals(bytes, parameter.Value);

                        // WHY: Keep this eager materialization explicit instead of using a spread.
                        // ReSharper disable once UseCollectionExpression
                        BytesAfterMutation = bytes.ToArray();
                        MutationCount++;
                    }
                    else
                    {
                        parameter.Value = 2L;
                    }
                }
            }
            else if (_schedule is "suppress")
            {
                var table = new DataTable();
                table.Columns.Add("Id", typeof(long));
                table.Columns.Add("Sequence", typeof(int));
                table.Rows.Add(999L, 0);
                Reader = new OwnedReader(table.CreateDataReader(), this, _schedule);

                return ValueTask.FromResult(InterceptionResult<DbDataReader>.SuppressWithResult(Reader));
            }

            return ValueTask.FromResult(result);
        }

        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default
        )
        {
            if (!Armed
                && result is MySqlDataReader native
                && eventData.CommandSource is CommandSource.LinqQuery
                && command.CommandText.Contains("`TypedReaderEdges`", StringComparison.Ordinal))
            {
                var fields = new string[native.FieldCount];

                for (var ordinal = 0; ordinal < fields.Length; ordinal++)
                {
                    fields[ordinal] = native.GetName(ordinal)
                        + ":"
                        + native.GetFieldType(ordinal)
                            .FullName
                        + ":"
                        + native.GetDataTypeName(ordinal);
                }

                NativeHeader = "FieldCount="
                    + native.FieldCount.ToString(CultureInfo.InvariantCulture)
                    + ";"
                    + string.Join(";", fields);
            }

            if (!Matches(command, eventData.CommandSource))
            {
                return ValueTask.FromResult(result);
            }

            ExecutedCount++;
            NativeReader = result as MySqlDataReader;

            if (_schedule is "executed-throws")
            {
                // WHY: A Host interceptor can fail before it returns its callback task; the exception then
                // reaches Graph synchronously instead of through the returned task.
                throw Primary;
            }

            if (_schedule is "replace")
            {
                // WHY: The Host returns a reader of its own and leaves the genuine native reader open; only Graph can
                // still close that original.
                var table = new DataTable();
                table.Columns.Add("Id", typeof(long));
                table.Columns.Add("Sequence", typeof(int));
                table.Rows.Add(999L, 0);
                Reader = new OwnedReader(table.CreateDataReader(), this, _schedule);

                return ValueTask.FromResult(Reader);
            }

            Reader = _schedule is "original" or "suppress"
                ? result
                : new OwnedReader(result, this, _schedule);

            if (_schedule is "cancel")
            {
                _operation.Cancel();
            }

            return ValueTask.FromResult(Reader);
        }

        public override ValueTask<InterceptionResult> DataReaderClosingAsync(
            DbCommand command,
            DataReaderClosingEventData eventData,
            InterceptionResult result
        )
        {
            if (Armed && ReferenceEquals(eventData.DataReader, Reader))
            {
                ClosingReader = eventData.DataReader;
            }

            return ValueTask.FromResult(result);
        }

        public override InterceptionResult DataReaderDisposing(
            DbCommand command,
            DataReaderDisposingEventData eventData,
            InterceptionResult result
        )
        {
            if (Armed && ReferenceEquals(eventData.DataReader, Reader))
            {
                DisposingReader = eventData.DataReader;
            }

            return result;
        }

        private bool Matches(
            DbCommand command,
            CommandSource source
        ) => Armed
            && source is CommandSource.LinqQuery
            && command.CommandText.Contains("`Id`", StringComparison.Ordinal)
            && command
                .Parameters
                .Cast<DbParameter>()
                .Any(parameter => parameter
                    .ParameterName
                    .TrimStart('@')
                    .StartsWith("doka_point_0_", StringComparison.Ordinal));
    }
}
