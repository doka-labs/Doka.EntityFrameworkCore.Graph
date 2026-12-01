namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostProofNormalPathTests
{
    private sealed class ProbeOriginal : MySqlGraphCommandDiagnosticsForwarder, IDisposable
    {
        private readonly ConstructionProbe _construction;

        public ProbeOriginal(
            ConstructionProbe construction
        )
        {
            _construction = construction;
            construction.Constructors++;
        }

        internal int ExecuteChecks { get; private set; }
        internal Task? FaultTask { get; init; }
        internal object?[] FaultArguments { get; private set; } = [];

        protected override IRelationalCommandDiagnosticsLogger Inner => throw new InvalidOperationException(
            "This test original has no unrequested underlying logger.");

        public void Dispose() => _construction.Disposals++;

        public override bool ShouldLogCommandExecute(
            DateTimeOffset now
        )
        {
            ExecuteChecks++;

            return false;
        }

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
        ) => CaptureFault(
        [
            connection, command, logCommandText, context, executeMethod, commandId, connectionId, exception,
            startTime, duration, commandSource, cancellationToken,
        ]);

        public override Task CommandCanceledAsync(
            IRelationalConnection connection,
            DbCommand command,
            string logCommandText,
            DbContext? context,
            DbCommandMethod executeMethod,
            Guid commandId,
            Guid connectionId,
            DateTimeOffset startTime,
            TimeSpan duration,
            CommandSource commandSource,
            CancellationToken cancellationToken
        ) => CaptureFault(
        [
            connection, command, logCommandText, context, executeMethod, commandId, connectionId, null,
            startTime, duration, commandSource, cancellationToken,
        ]);

        private Task CaptureFault(
            object?[] arguments
        )
        {
            // WHY: This oracle transfers an already-issued fault Task unchanged; observing cancellation would replace
            // the failure being tested.

            FaultArguments = arguments;

            return FaultTask ?? throw new InvalidOperationException("The test original needs an explicit fault Task.");
        }
    }
}
