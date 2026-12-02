namespace Doka.Graph.Tests;

internal static partial class GraphJourneyFootprintFixtures
{
    /// <summary>Exposes the second-read gate/markers without forging batches or coverage certificates.</summary>
    internal sealed class FailureControl : IDisposable
    {
        private readonly CancellationTokenSource? _cancellation;
        private readonly TaskCompletionSource? _release;

        private readonly TaskCompletionSource? _started;

        // WHY: The field keyword would drop readonly; a get-only class property gets a mutable backing field.
        // ReSharper disable once ReplaceWithFieldKeyword
        private readonly CancellationToken _testToken;
        private bool _cleanupClaimed;

        internal FailureControl(
            FailureCase variant,
            CancellationToken cancellationToken
        )
        {
            if (variant is not (FailureCase.Read
                or FailureCase.ReadAndCleanup
                or FailureCase.Cancellation
                or FailureCase.TransitionBudget))
            {
                throw new ArgumentOutOfRangeException(nameof(variant));
            }

            Case = variant;
            _testToken = cancellationToken;

            if (variant is FailureCase.Cancellation)
            {
                _cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                _started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                _release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            }
            else if (variant is FailureCase.Read or FailureCase.ReadAndCleanup)
            {
                ReadMarker = new InvalidOperationException("The arranged second cut read failed.");
                CleanupMarker = variant is FailureCase.ReadAndCleanup
                    ? new IOException("The independently arranged cut cleanup failed.")
                    : null;
            }
        }

        internal FailureCase Case { get; }
        internal InvalidOperationException? ReadMarker { get; }
        internal IOException? CleanupMarker { get; }
        internal CancellationToken OperationToken => _cancellation?.Token ?? _testToken;

        /// <summary>Await with the test token; inspect scope ownership before canceling the operation.</summary>
        internal Task ReadStarted => _started?.Task
            ?? throw new InvalidOperationException("Only the cancellation fixture has a read gate.");

        public void Dispose() => _cancellation?.Dispose();

        internal void CancelOperation() => _cancellation!.Cancel();
        internal void ReleaseRead() => _release!.TrySetResult();

        internal async ValueTask BeforeSecondReadAsync(
            CancellationToken cancellationToken
        )
        {
            if (Case is FailureCase.Cancellation)
            {
                _started!.TrySetResult();
                await _release!.Task.WaitAsync(cancellationToken);
            }
            else if (ReadMarker is { } failure)
            {
                throw failure;
            }
        }

        internal Exception? ClaimCleanupFailure()
        {
            if (_cleanupClaimed)
            {
                return null;
            }

            _cleanupClaimed = true;

            return CleanupMarker;
        }
    }
}
