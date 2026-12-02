namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativePhysicalSourceTests
{
    private sealed class BinaryParameterOwnership : DbCommandInterceptor
    {
        internal int Executed { get; private set; }
        internal bool NativeCommand { get; private set; }
        internal byte[]? Before { get; private set; }
        internal byte[]? CommandValue { get; private set; }

        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default
        )
        {
            if (command.Parameters.Contains("@ownedBinary"))
            {
                Executed++;
                NativeCommand = command is MySqlCommand;
                CommandValue = command.Parameters["@ownedBinary"].Value as byte[]
                    ?? throw new InvalidOperationException("The actual owned binary command value is absent.");

                Before = (byte[])CommandValue.Clone();
            }

            return ValueTask.FromResult(result);
        }
    }

    // WHY: Interceptors observe transferred readers but do not own them. Keep only their
    // counters after transfer so test teardown cannot hide a missing consumer disposal.
    private sealed class PhysicalReadObservation
    {
        internal int ReadCalls { get; set; }
        internal bool Disposed { get; set; }
    }
}
