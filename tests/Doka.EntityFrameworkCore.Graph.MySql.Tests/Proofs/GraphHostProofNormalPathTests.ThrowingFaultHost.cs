namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostProofNormalPathTests
{
    private sealed class ThrowingFaultHost : DbCommandInterceptor
    {
        private readonly Exception _failure;

        public ThrowingFaultHost(
            Exception failure
        )
        {
            _failure = failure;
        }

        internal MySqlGraphHostProofAuthority? Authority { get; set; }
        internal CancellationToken? SynchronousCancellation { get; set; }
        internal int Callbacks { get; private set; }
        internal bool? SawRetired { get; private set; }
        internal Exception? NativeFailure { get; private set; }
        internal CancellationToken CallbackToken { get; private set; }

        public override InterceptionResult<int> NonQueryExecuting(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result
        )
        {
            if (SynchronousCancellation is { } cancellationToken)
            {
                throw new OperationCanceledException(cancellationToken);
            }

            return result;
        }

        public override void CommandFailed(
            DbCommand command,
            CommandErrorEventData eventData
        ) => throw Capture(eventData.Exception, CancellationToken.None);

        public override Task CommandFailedAsync(
            DbCommand command,
            CommandErrorEventData eventData,
            CancellationToken cancellationToken = default
        ) => throw Capture(eventData.Exception, cancellationToken);

        public override void CommandCanceled(
            DbCommand command,
            CommandEndEventData eventData
        ) => throw Capture(null, CancellationToken.None);

        public override Task CommandCanceledAsync(
            DbCommand command,
            CommandEndEventData eventData,
            CancellationToken cancellationToken = default
        ) => throw Capture(null, cancellationToken);

        private Exception Capture(
            Exception? nativeFailure,
            CancellationToken cancellationToken
        )
        {
            Callbacks++;
            SawRetired = Authority?.IsRetired;
            NativeFailure = nativeFailure;
            CallbackToken = cancellationToken;

            return _failure;
        }
    }
}
