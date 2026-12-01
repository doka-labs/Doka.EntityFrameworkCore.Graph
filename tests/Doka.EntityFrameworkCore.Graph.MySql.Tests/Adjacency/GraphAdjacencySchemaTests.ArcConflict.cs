namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphAdjacencySchemaTests
{
    /// <summary>Supplies a real FK-valid duplicate immediately before the second generation's native insert.</summary>
    private sealed class ArcConflict : DbCommandInterceptor
    {
        private int _inserts;
        internal string InsertPrefix { get; set; } = "unarmed";
        internal bool Armed { get; set; }
        internal bool Injected { get; private set; }
        internal MySqlException? Duplicate { get; private set; }

        /// <inheritdoc />
        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        )
        {
            if (!Armed
                || Injected
                || !command.CommandText.StartsWith(InsertPrefix, StringComparison.Ordinal)
                || ++_inserts != 3)
            {
                return result;
            }

            // WHY: Two real G1 orientations precede this G2 insert. Executing the same prepared
            // native insert once supplies real FK-valid rows; the product then receives real 1062.
            Injected = true;
            await using var duplicate = command.Connection?.CreateCommand()
                ?? throw new InvalidOperationException("The intercepted native command lost its connection.");

            duplicate.Transaction = command.Transaction;
            duplicate.CommandText = command.CommandText;

            // WHY: Clone native parameters in their original binding order.
            for (var parameterIndex = 0; parameterIndex < command.Parameters.Count; parameterIndex++)
            {
                var original = command.Parameters[parameterIndex];
                var copy = duplicate.CreateParameter();
                copy.ParameterName = original.ParameterName;
                copy.DbType = original.DbType;
                copy.Direction = original.Direction;
                copy.Precision = original.Precision;
                copy.Scale = original.Scale;
                copy.Size = original.Size;
                copy.Value = original.Value;
                duplicate.Parameters.Add(copy);
            }

            await duplicate.ExecuteNonQueryAsync(cancellationToken);

            return result;
        }

        /// <inheritdoc />
        public override Task CommandFailedAsync(
            DbCommand command,
            CommandErrorEventData eventData,
            CancellationToken cancellationToken = default
        )
        {
            if (Armed
                && command.CommandText.StartsWith(InsertPrefix, StringComparison.Ordinal)
                && eventData.Exception is MySqlException { Number: 1062 } duplicate)
            {
                Duplicate = duplicate;
            }

            return Task.CompletedTask;
        }
    }
}
