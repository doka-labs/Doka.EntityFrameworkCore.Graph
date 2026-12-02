namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeFaultOriginTests
{
    private sealed class PendingErrorOriginal : DecisionsOriginal
    {
        public PendingErrorOriginal(
            IRelationalCommandDiagnosticsLogger inner
        )
            : base(inner) { }

        internal TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int ErrorCalls { get; private set; }
        internal int NativeErrors { get; private set; }

        public override Task CommandErrorAsync(
            IRelationalConnection connection,
            DbCommand command,
            string logCommandText,
            DbContext? context,
            DbCommandMethod executeMethod,
            Guid commandId,
            Guid connectionId,
            Exception exception,
            DateTimeOffset startTime,
            TimeSpan duration,
            CommandSource commandSource,
            CancellationToken cancellationToken
        )
        {
            ErrorCalls++;

            if (exception is MySqlException { Number: 1062 })
            {
                NativeErrors++;
            }

            Entered.TrySetResult();

            return Release.Task;
        }
    }
}
