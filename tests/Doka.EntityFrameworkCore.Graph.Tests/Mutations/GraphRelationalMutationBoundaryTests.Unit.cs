namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphRelationalMutationBoundaryTests
{
    private sealed class Unit
        : IGraphRelationalMutationUnit<Scope, TestWitness, int>
    {
        private readonly Probe _probe;

        public Unit(
            Probe probe,
            GraphBinding binding
        )
        {
            _probe = probe;
            Binding = binding;
            Execution = new GraphExecutionScope(
                new GraphQueryOptions(),
                timeProvider: null,
                observations: null,
                cancellationToken: TestContext.Current.CancellationToken);
        }

        internal Exception? Failure { get; set; }
        internal Exception? QuiesceFailure { get; set; }
        internal Exception? DisposeFailure { get; set; }
        internal Action? Disposing { get; set; }
        internal int DisposeCount { get; private set; }

        internal GraphRelationalMutationReconciliation Reconciliation { get; set; } =
            GraphRelationalMutationReconciliation.ProtectedPrefixRestored;

        public GraphBinding Binding { get; }

        public GraphExecutionScope Execution { get; }

        public ValueTask<int> ExecuteAsync(
            Scope scope,
            CancellationToken cancellationToken
        )
        {
            _probe.Trace.Add("execute");

            return Failure is { } failure
                ? ValueTask.FromException<int>(failure)
                : ValueTask.FromResult(17);
        }

        public ValueTask QuiesceAsync(
            Exception? primary
        )
        {
            _probe.Trace.Add(
                primary is null
                    ? "quiesce"
                    : "quiesce-failed");

            return QuiesceFailure is { } failure
                ? ValueTask.FromException(failure)
                : ValueTask.CompletedTask;
        }

        public ValueTask<GraphRelationalMutationReconciliation> ReconcileRollbackAsync(
            Scope scope,
            TestWitness witness,
            CancellationToken cleanupCancellationToken
        )
        {
            _probe.Trace.Add("reconcile");
            _probe.CleanupTokens.Add(cleanupCancellationToken);
            Assert.False(_probe.Boundary.GatesReleased);

            return ValueTask.FromResult(Reconciliation);
        }

        public void Complete(
            Scope scope
        ) => _probe.Trace.Add("complete-unit");

        public ValueTask DisposeAsync()
        {
            DisposeCount++;
            _probe.Trace.Add("dispose-unit");
            Disposing?.Invoke();

            return DisposeFailure is { } failure
                ? ValueTask.FromException(failure)
                : ValueTask.CompletedTask;
        }
    }
}
