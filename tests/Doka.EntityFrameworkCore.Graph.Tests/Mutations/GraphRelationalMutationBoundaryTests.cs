namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Verifies shared failure ordering independently of native producer qualification.</summary>
public sealed partial class GraphRelationalMutationBoundaryTests
{
    private sealed class Probe : IDisposable
    {
        private readonly MappingContext _context;
        private readonly OfflineModelFixture _fixture = new();

        internal Probe()
        {
            _context = _fixture.Create(MappingDefinitions.ConfigureBasic);
            Boundary = new Boundary();
            Scope = new Scope(this);
            Unit = new Unit(this, GraphBinding.Create(_context, typeof(BasicGraph)));
            Factory = new Factory(this);
        }

        internal List<string> Trace { get; } = [];
        internal List<CancellationToken> CleanupTokens { get; } = [];
        internal Boundary Boundary { get; }
        internal Scope Scope { get; }
        internal Unit Unit { get; }
        private Factory Factory { get; }

        public void Dispose()
        {
            _context.Dispose();
            _fixture.Dispose();
        }

        internal Task<int> RunAsync(
            CancellationToken cancellationToken
        ) => RunAsync(null, cancellationToken);

        internal Task<int> RunAsync(
            Exception? preparation,
            CancellationToken cancellationToken
        ) => GraphRelationalMutationBoundaryRunner.RunAsync<Unit, Scope, TestWitness, int>(
            Unit,
            Boundary,
            Factory,
            cancellationToken,
            preparation);
    }

    private sealed class Boundary : GraphRelationalMutationBoundary
    {
        internal Boundary()
        {
            EntryTransactionActive = true;
            SupportsSavepoints = true;
            MarkerCreated = true;
        }

        internal bool QualifiedMarker { get; set; } = true;
        internal override bool HasQualifiedRollbackMarker => QualifiedMarker;
        internal override bool MarkerCreationAttempted => true;
        internal override bool EffectsMayHaveDispatched => true;
    }

    private sealed record TestWitness(
        bool Active,
        Exception? AddressFailure
    ) : IGraphRelationalMutationWitness;

    private sealed class Factory : IGraphRelationalMutationScopeFactory<Scope>
    {
        private readonly Probe _probe;

        public Factory(
            Probe probe
        )
        {
            _probe = probe;
        }

        public ValueTask<Scope> OpenAsync(
            GraphBinding binding,
            GraphExecutionScope execution,
            GraphRelationalMutationBoundary boundary,
            CancellationToken cancellationToken
        )
        {
            _probe.Trace.Add("open");
            Assert.Same(_probe.Boundary, boundary);
            Assert.Same(_probe.Unit.Binding, binding);
            Assert.Same(_probe.Unit.Execution, execution);

            return ValueTask.FromResult(_probe.Scope);
        }
    }
}
