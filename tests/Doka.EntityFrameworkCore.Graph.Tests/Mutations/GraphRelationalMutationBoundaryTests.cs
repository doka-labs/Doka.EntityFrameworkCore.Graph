namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Verifies shared failure ordering independently of native producer qualification.</summary>
public sealed class GraphRelationalMutationBoundaryTests
{
    [Fact]
    public async Task RunAsync_Success_PublishesAfterCompletionAndBothDisposals()
    {
        // Arrange
        using var probe = new Probe();

        // Act
        var result = await probe.RunAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(17, result);
        Assert.Equal(
            [
                "open", "execute", "quiesce", "complete-scope", "complete-unit", "dispose-unit",
                "dispose-scope",
            ],
            probe.Trace);

        Assert.True(probe.Boundary.GatesReleased);
        Assert.Equal(0, probe.Scope.WitnessCount);
    }

    [Fact]
    public async Task RunAsync_Failure_PreservesPrimaryAndReconcilesBeforeReleasingGates()
    {
        // Arrange
        using var probe = new Probe();
        var primary = new InvalidOperationException("original");
        probe.Unit.Failure = primary;

        // Act
        var error = await Record.ExceptionAsync(() => probe.RunAsync(TestContext.Current.CancellationToken));

        // Assert
        Assert.Same(primary, error);
        Assert.Equal(
            [
                "open", "execute", "quiesce-failed", "compensate", "witness-1", "reconcile",
                "dispose-unit", "witness-2", "dispose-scope",
            ],
            probe.Trace);

        var info = Assert.IsType<GraphFailureInfo>(GraphFailures.Inspect(primary));
        Assert.Equal(GraphRollbackDisposition.ScopeRolledBackHostUsable, info.Disposition);
        Assert.Empty(info.CleanupFailures);
    }

    [Fact]
    public async Task RunAsync_Disposal_ChangeRequiresAFreshFinalNativeWitness()
    {
        // Arrange
        using var probe = new Probe();
        var primary = new InvalidOperationException("original");
        probe.Unit.Failure = primary;
        var active = true;
        probe.Scope.Witness = _ => new TestWitness(active, null);
        probe.Unit.Disposing = () => active = false;

        // Act
        var error = await Record.ExceptionAsync(() => probe.RunAsync(TestContext.Current.CancellationToken));

        // Assert
        Assert.Same(primary, error);
        Assert.Equal(2, probe.Scope.WitnessCount);
        Assert.Equal(
            GraphRollbackDisposition.Unknown,
            GraphFailures.Inspect(primary)
                ?.Disposition);
    }

    [Fact]
    public async Task RunAsync_IndependentCleanupFailures_RemainOrderedWithoutReplacingPrimary()
    {
        // Arrange
        using var probe = new Probe();
        var primary = new InvalidOperationException("original");
        var quiesce = new IOException("reader");
        var compensation = new IOException("rollback");
        var unitDispose = new IOException("stage");
        var scopeDispose = new IOException("lease");
        probe.Unit.Failure = primary;
        probe.Unit.QuiesceFailure = quiesce;
        probe.Scope.CompensationFailure = compensation;
        probe.Unit.DisposeFailure = unitDispose;
        probe.Scope.DisposeFailure = scopeDispose;

        // Act
        var error = await Record.ExceptionAsync(() => probe.RunAsync(TestContext.Current.CancellationToken));

        // Assert
        Assert.Same(primary, error);
        var info = Assert.IsType<GraphFailureInfo>(GraphFailures.Inspect(primary));
        Assert.Equal(GraphRollbackDisposition.HostRollbackRequired, info.Disposition);
        Assert.Equal([quiesce, compensation, unitDispose, scopeDispose], info.CleanupFailures);
        Assert.Equal(2, probe.Scope.WitnessCount);
        Assert.Equal(1, probe.Unit.DisposeCount);
    }

    [Fact]
    public async Task RunAsync_PreparationFailure_NeverOpensANativeScopeButDisposesInputs()
    {
        // Arrange
        using var probe = new Probe();
        var primary = new ArgumentException("preparation");

        // Act
        var error = await Record.ExceptionAsync(() => probe.RunAsync(primary, TestContext.Current.CancellationToken));

        // Assert
        Assert.Same(primary, error);
        Assert.Equal(["quiesce-failed", "dispose-unit"], probe.Trace);
        Assert.Equal(
            GraphRollbackDisposition.Unknown,
            GraphFailures.Inspect(primary)
                ?.Disposition);

        Assert.Equal(0, probe.Scope.WitnessCount);
    }

    [Theory]
    [InlineData(false, false, GraphRollbackDisposition.Unknown)]
    [InlineData(true, false, GraphRollbackDisposition.HostRollbackRequired)]
    [InlineData(true, true, GraphRollbackDisposition.ScopeRolledBackHostUsable)]
    public async Task RunAsync_SuccessfulRollbackAlone_DoesNotEstablishUsableHost(
        bool entryActive,
        bool qualifiedMarker,
        GraphRollbackDisposition expected
    )
    {
        // Arrange
        using var probe = new Probe();
        var primary = new InvalidOperationException("original");
        probe.Unit.Failure = primary;
        probe.Boundary.EntryTransactionActive = entryActive;
        probe.Boundary.QualifiedMarker = qualifiedMarker;

        // Act
        var error = await Record.ExceptionAsync(() => probe.RunAsync(TestContext.Current.CancellationToken));

        // Assert
        Assert.Same(primary, error);
        Assert.Equal(
            expected,
            GraphFailures.Inspect(primary)
                ?.Disposition);
    }

    [Theory]
    [InlineData(2, GraphRollbackDisposition.Unknown)]
    [InlineData(
        3,
        GraphRollbackDisposition.HostAlreadyRolledBack)]
    public async Task RunAsync_InactiveNativeState_RequiresQualifiedAbortReconciliation(
        int reconciliation,
        GraphRollbackDisposition expected
    )
    {
        // Arrange
        using var probe = new Probe();
        var primary = new InvalidOperationException("original");
        probe.Unit.Failure = primary;
        probe.Unit.Reconciliation = (GraphRelationalMutationReconciliation)reconciliation;
        probe.Scope.Witness = _ => new TestWitness(false, null);

        // Act
        var error = await Record.ExceptionAsync(() => probe.RunAsync(TestContext.Current.CancellationToken));

        // Assert
        Assert.Same(primary, error);
        Assert.Equal(
            expected,
            GraphFailures.Inspect(primary)
                ?.Disposition);
    }

    [Fact]
    public async Task RunAsync_MissingFinalWitness_OverridesAnEarlierUsableObservation()
    {
        // Arrange
        using var probe = new Probe();
        var primary = new InvalidOperationException("original");
        var witnessFailure = new IOException("last native probe");
        probe.Unit.Failure = primary;
        probe.Scope.Witness = index => index == 1
            ? new TestWitness(true, null)
            : throw witnessFailure;

        // Act
        var error = await Record.ExceptionAsync(() => probe.RunAsync(TestContext.Current.CancellationToken));

        // Assert
        Assert.Same(primary, error);
        var info = Assert.IsType<GraphFailureInfo>(GraphFailures.Inspect(primary));
        Assert.Equal(GraphRollbackDisposition.Unknown, info.Disposition);
        Assert.Same(witnessFailure, Assert.Single(info.CleanupFailures));
        Assert.True(probe.Boundary.GatesReleased);
    }

    [Fact]
    public async Task RunAsync_Cleanup_UsesIndependentTokenAndPreservesCanceledExceptionIdentity()
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        using var probe = new Probe();
        var primary = new OperationCanceledException(cancellation.Token);
        probe.Unit.Failure = primary;

        // Act
        var error = await Record.ExceptionAsync(() =>
            probe.RunAsync(preparation: null, cancellationToken: cancellation.Token));

        // Assert
        Assert.Same(primary, error);
        Assert.Equal(
            cancellation.Token,
            Assert.IsType<OperationCanceledException>(error)
                .CancellationToken);

        Assert.All(probe.CleanupTokens, cancellationToken => Assert.False(cancellationToken.CanBeCanceled));
        Assert.Equal(
            GraphRollbackDisposition.ScopeRolledBackHostUsable,
            GraphFailures.Inspect(primary)
                ?.Disposition);
    }

    [Fact]
    public async Task RunAsync_RecordedDisposalFailure_IsPromotedOnceAndCannotReturnSuccess()
    {
        // Arrange
        using var probe = new Probe();
        var cleanup = new IOException("owned lease");
        probe.Scope.RecordedDisposeFailure = cleanup;

        // Act
        var error = await Record.ExceptionAsync(() => probe.RunAsync(TestContext.Current.CancellationToken));

        // Assert
        Assert.Same(cleanup, error);
        Assert.Empty(
            Assert.IsType<GraphFailureInfo>(GraphFailures.Inspect(cleanup))
                .CleanupFailures);

        Assert.Equal(1, probe.Unit.DisposeCount);
        Assert.Equal(2, probe.Scope.DisposeCount);
        Assert.DoesNotContain("compensate", probe.Trace);
    }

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
