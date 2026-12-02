namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphRelationalMutationBoundaryTests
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
}
