namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class GraphRelationalDbMutationInputStage
{
    /// <summary>Owns one returned scalar reader while verifying its actual assigned native ordinal.</summary>
    internal static async ValueTask<long> ReadOrdinalAsync(
        DbDataReader reader,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(reader);
        Exception? failure = null;
        long ordinal = 0;

        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!await reader
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                throw Invalid("A native input insert did not return its actual assigned ordinal.");
            }

            ordinal = reader.GetInt64(0);

            if (ordinal <= 0
                || await reader
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false))
            {
                throw Invalid("A native input insert did not return exactly one positive Int64 ordinal.");
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        GraphReadCleanup.Throw(
            await GraphReadCleanup
                .CaptureAsync(reader, failure)
                .ConfigureAwait(false));

        return ordinal;
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private async ValueTask<InputPage> ReadPageAsync(
        long after,
        CancellationToken cancellationToken
    )
    {
        Validate(cancellationToken);
        var capacity = MaximumBufferedRows;

        if (Execution.RemainingRetainedRecords is { } remaining)
        {
            capacity = (int)Math.Min(capacity, Math.Max(0, (remaining - 1) / (_columns.Count + 1L)));
        }

        if (capacity == 0)
        {
            throw Execution.CreateBudgetExceededException(GraphBudgetKind.RetainedSearchStates);
        }

        var page = new InputPage(Execution, checked(capacity * (_columns.Count + 1L) + 1));

        DbCommand? command = null;
        DbDataReader? reader = null;
        Exception? failure = null;

        try
        {
            var afterSlot = _sql.GenerateParameterName("dg_input_after");
            var takeSlot = _sql.GenerateParameterName("dg_input_take");
            command = _lease.CreateCommand(
                _workspace.ReadInputPageSql(
                    _table,
                    _names,
                    _ordinal,
                    afterSlot,
                    takeSlot),
                cancellationToken);

            command.Parameters.Add(_integer.CreateParameter(command, afterSlot, after, false));
            command.Parameters.Add(_integer.CreateParameter(command, takeSlot, (long)capacity, false));
            reader = await command
                .ExecuteReaderAsync(cancellationToken)
                .ConfigureAwait(false);

            while (await reader
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                Validate(cancellationToken);
                Execution.AcquireTransition();

                if (page.Rows.Count == capacity)
                {
                    throw Invalid("A native bounded input query exceeded its reserved row capacity.");
                }

                var ordinal = reader.GetInt64(0);

                if (ordinal <= 0)
                {
                    throw Invalid("A native input page contains an invalid assigned ordinal.");
                }

                var values = new object?[_columns.Count];

                for (var index = 0; index < values.Length; index++)
                {
                    values[index] = GraphRelationalMappedReader.ReadValue(reader, index + 1, _columns[index].Mapping);
                }

                page.Rows.Add(new GraphRelationalMutationInputRow(ordinal - 1, values));
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await GraphReadCleanup
            .CaptureAsync(reader, failure)
            .ConfigureAwait(false);

        failure = await GraphReadCleanup
            .CaptureAsync(command, failure)
            .ConfigureAwait(false);

        if (failure is not null)
        {
            GraphReadCleanup.Throw(GraphReadCleanup.Capture(page, failure));
        }

        return page;
    }

    private sealed class InputPage : IDisposable
    {
        private readonly GraphExecutionScope _execution;
        private long _retained;

        internal InputPage(
            GraphExecutionScope execution,
            long retained
        )
        {
            execution.Retain(retained);
            _execution = execution;
            _retained = retained;
        }

        internal List<GraphRelationalMutationInputRow> Rows { get; } = [];

        public void Dispose()
        {
            // WHY: Clear the indexed page buffers before releasing the page's retained-record ownership.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < Rows.Count; index++)
            {
                Array.Clear(Rows[index].Values);
            }

            Rows.Clear();
            _execution.Release(_retained);
            _retained = 0;
        }
    }
}
