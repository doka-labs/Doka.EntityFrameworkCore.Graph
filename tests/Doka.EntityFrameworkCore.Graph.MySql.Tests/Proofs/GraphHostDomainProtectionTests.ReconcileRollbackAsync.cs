namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostDomainProtectionTests
{
    /// <summary>Does not declare protection restored before real marker rollback and release.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task
        ReconcileRollbackAsync_HostProtection_RejectsAnUncompensatedMarkerAndInvalidatesForwardObservations(
            string target
        )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = GraphBinding.Create(context, typeof(HostGraph));
        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        var boundary = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        using var protection = await MySqlGraphHostDomainProtection.AcquireAsync(
            scope,
            [Request(binding)],
            cancellationToken);

        var witness = await MySqlGraphMutationWitness.CaptureAsync(scope, cancellationToken)
            ?? throw new InvalidOperationException("The original native epoch has no usable cleanup witness.");

        var forwardWitness = protection.Witnesses[0];

        // Act
        var result = await protection.ReconcileRollbackAsync(scope, boundary, witness, cancellationToken);

        // WHY: Record.Exception invokes this check synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var forward = Record.Exception(protection.Validate);
        var scalar = Record.Exception(() => _ = forwardWitness.CurrentVersion);
        var rolledBack = boundary.MarkerRolledBack;
        var released = boundary.MarkerReleased;
        await scope.CompensateAsync(
            new InvalidOperationException("End uncompensated-marker control."),
            cancellationToken);

        // Assert
        Assert.Equal(MySqlGraphHostProtectionRollback.Unverified, result);
        Assert.True(boundary.MarkerCreated);
        Assert.False(rolledBack);
        Assert.False(released);
        Assert.True(witness.Active);
        Assert.IsType<InvalidOperationException>(forward);
        Assert.IsType<ObjectDisposedException>(scalar);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Does not traverse cleared client witnesses or mint restoration from a disposed handle.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ReconcileRollbackAsync_DisposedHostProtection_ReturnsUnverifiedAfterRealMarkerRollback(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = GraphBinding.Create(context, typeof(HostGraph));
        var execution = new GraphExecutionScope(
            binding.QueryOptions with { MaxRetainedSearchStates = 1000 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        var protection = await MySqlGraphHostDomainProtection.AcquireAsync(
            scope,
            [Request(binding)],
            cancellationToken);

        protection.Dispose();
        await scope.CompensateAsync(new InvalidOperationException("End disposed-handle control."), cancellationToken);
        var witness = await MySqlGraphMutationWitness.CaptureAsync(scope, cancellationToken)
            ?? throw new InvalidOperationException("The original native epoch has no usable cleanup witness.");

        // Act
        var result = await protection.ReconcileRollbackAsync(scope, boundary, witness, cancellationToken);

        // WHY: The explicit release of scope creates the expired/released-owner state tested by the following
        // operation (Assert.Equal(MySqlGraphHostProtectionRollback.Unverified, result);); automatic scope cleanup
        // occurs too late.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();

        // Assert
        Assert.Equal(MySqlGraphHostProtectionRollback.Unverified, result);
        Assert.True(boundary.MarkerRolledBack);
        Assert.True(boundary.MarkerReleased);
        Assert.True(witness.Active);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
