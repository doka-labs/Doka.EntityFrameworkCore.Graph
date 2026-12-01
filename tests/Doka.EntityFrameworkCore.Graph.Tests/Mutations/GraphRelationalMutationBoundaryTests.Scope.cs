namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphRelationalMutationBoundaryTests
{
    private sealed class Scope : IGraphRelationalMutationScope<TestWitness>
    {
        private readonly Probe _probe;

        public Scope(
            Probe probe
        )
        {
            _probe = probe;
        }

        internal Func<int, TestWitness?> Witness { get; set; } = _ => new TestWitness(true, null);
        internal int WitnessCount { get; private set; }
        internal int DisposeCount { get; private set; }
        internal Exception? CompensationFailure { get; set; }
        internal Exception? DisposeFailure { get; set; }
        internal Exception? RecordedDisposeFailure { get; set; }

        public ValueTask CompleteAsync(
            CancellationToken cancellationToken
        )
        {
            _probe.Trace.Add("complete-scope");
            _probe.Boundary.CompletionValidated = true;
            _probe.Boundary.CloseCompleted = true;
            _probe.Boundary.MarkerReleased = true;

            return ValueTask.CompletedTask;
        }

        public ValueTask CompensateAsync(
            Exception primary,
            CancellationToken cleanupCancellationToken
        )
        {
            _probe.Trace.Add("compensate");
            _probe.CleanupTokens.Add(cleanupCancellationToken);
            _probe.Boundary.MarkerRolledBack = true;
            _probe.Boundary.MarkerReleased = true;
            _probe.Boundary.CloseCompleted = true;

            return CompensationFailure is { } failure
                ? ValueTask.FromException(failure)
                : ValueTask.CompletedTask;
        }

        public ValueTask<TestWitness?> CaptureWitnessAsync(
            CancellationToken cleanupCancellationToken
        )
        {
            WitnessCount++;
            _probe.Trace.Add("witness-" + WitnessCount.ToString(CultureInfo.InvariantCulture));
            _probe.CleanupTokens.Add(cleanupCancellationToken);

            return ValueTask.FromResult(Witness(WitnessCount));
        }

        public ValueTask DisposeAsync()
        {
            DisposeCount++;
            _probe.Trace.Add("dispose-scope");
            _probe.Boundary.GatesReleased = true;

            if (RecordedDisposeFailure is { } recorded
                && DisposeCount == 1)
            {
                _probe.Boundary.RecordCleanup(recorded);
            }

            return DisposeFailure is { } failure
                ? ValueTask.FromException(failure)
                : ValueTask.CompletedTask;
        }
    }
}
