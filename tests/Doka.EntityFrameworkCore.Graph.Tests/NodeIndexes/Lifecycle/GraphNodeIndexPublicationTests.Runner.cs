namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphNodeIndexPublicationTests
{
    private sealed class Boundary : GraphRelationalMutationBoundary
    {
        internal Boundary()
        {
            EntryTransactionActive = true;
            SupportsSavepoints = true;
            MarkerCreated = true;
        }

        internal override bool HasQualifiedRollbackMarker => true;
        internal override bool MarkerCreationAttempted => true;
        internal override bool EffectsMayHaveDispatched => false;
    }

    private sealed class Witness : IGraphRelationalMutationWitness
    {
        public bool Active => true;
        public Exception? AddressFailure => null;
    }

    private sealed class Probe : IGraphRelationalMutationUnit<Scope, Witness, int>,
        IGraphRelationalMutationScopeFactory<Scope>
    {
        private readonly string _failurePoint;
        private readonly Fixture _fixture;
        private readonly int _publications;
        private bool _disposed;
        private GraphRelationalReadSession? _session;

        internal Probe(
            Fixture fixture,
            string failurePoint,
            int publications,
            CancellationToken cancellationToken
        )
        {
            _fixture = fixture;
            _failurePoint = failurePoint;
            _publications = publications;
            Execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        }

        internal Boundary Boundary { get; } = new();
        internal List<object> Published { get; } = [];
        internal bool Executed { get; private set; }

        internal bool ReleaseGates => _failurePoint is not "gate";

        public ValueTask<Scope> OpenAsync(
            GraphBinding binding,
            GraphExecutionScope execution,
            GraphRelationalMutationBoundary boundary,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult(new Scope(this));

        public GraphBinding Binding => _fixture.Binding.Host;
        public GraphExecutionScope Execution { get; }

        public async ValueTask<int> ExecuteAsync(
            Scope scope,
            CancellationToken cancellationToken
        )
        {
            _session = await SqliteGraphReadPlatform.Instance.OpenSessionAsync(Binding, Execution, cancellationToken);
            _session.BindMutationBoundary(Boundary);

            // WHY: Complete real source capture and publication before injecting any late boundary failure.
            for (var index = 0; index < _publications; index++)
            {
                object snapshot = _fixture.Binding.Descriptor.Kind is GraphNodeIndexKind.Kd
                    ? await GraphNodeIndexGenerationBuilder<int, long>.BuildKdAsync(
                        _fixture.Binding,
                        _session,
                        cancellationToken)
                    : await GraphNodeIndexGenerationBuilder<int, long>.BuildOrderedAsync<long>(
                        _fixture.Binding,
                        _session,
                        cancellationToken);

                Published.Add(snapshot);
            }

            Executed = true;

            return Published.Count;
        }

        public ValueTask QuiesceAsync(
            Exception? primary
        ) => ValueTask.CompletedTask;

        public ValueTask<GraphRelationalMutationReconciliation> ReconcileRollbackAsync(
            Scope scope,
            Witness witness,
            CancellationToken cleanupCancellationToken
        ) => ValueTask.FromResult(GraphRelationalMutationReconciliation.ProtectedPrefixRestored);

        public void Complete(
            Scope scope
        ) => Fail("unit-complete");

        public async ValueTask DisposeAsync()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            var session = _session;
            _session = null;

            if (session is not null)
            {
                await session.DisposeAsync();
            }

            Fail("unit-dispose");
        }

        internal Task<int> RunAsync(
            CancellationToken cancellationToken
        ) => GraphRelationalMutationBoundaryRunner.RunAsync<Probe, Scope, Witness, int>(
            this,
            Boundary,
            this,
            cancellationToken);

        internal void Fail(
            string point
        )
        {
            if (_failurePoint == point)
            {
                throw new IOException("Injected late publication failure: " + point);
            }
        }
    }

    private sealed class Scope : IGraphRelationalMutationScope<Witness>
    {
        private readonly Probe _probe;

        internal Scope(
            Probe probe
        )
        {
            _probe = probe;
        }

        public ValueTask CompleteAsync(
            CancellationToken cancellationToken
        )
        {
            _probe.Fail("scope-complete");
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
            _probe.Boundary.MarkerRolledBack = true;
            _probe.Boundary.MarkerReleased = true;
            _probe.Boundary.CloseCompleted = true;

            return ValueTask.CompletedTask;
        }

        public ValueTask<Witness?> CaptureWitnessAsync(
            CancellationToken cleanupCancellationToken
        ) => ValueTask.FromResult<Witness?>(new Witness());

        public ValueTask DisposeAsync()
        {
            _probe.Boundary.GatesReleased = _probe.ReleaseGates;
            _probe.Fail("scope-dispose");

            return ValueTask.CompletedTask;
        }
    }
}
