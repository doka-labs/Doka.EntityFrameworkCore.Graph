namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostDomainProtectionTests
{
    /// <summary>Preserves an actual compensation read failure together with independent reader disposal.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task
        TryReadCleanupTransactionStateAsync_CompensationHealth_RetainsOriginalReadBeforeIndependentReaderDisposal(
            string target
        )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        var readFailure = new InvalidOperationException("Injected compensation probe read failure.");
        var cleanupFailure = new IOException("Injected independent compensation reader disposal failure.");
        var fault = new CatalogReaderFault(readFailure, cleanupFailure);
        await using var context = database.CreateContext(interceptor: fault);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(HostGraph));
        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        var boundary = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        var primary = new InvalidOperationException("Original mutation primary.");
        boundary.RecordPrimary(primary);
        fault.Prefix = GraphNativeTransactionOracle.HealthSql(scope.Lease);
        fault.Armed = true;

        // Act
        var observed = await MySqlGraphRuntimeFacts.TryReadCleanupTransactionStateAsync(
            scope.Lease,
            boundary,
            cancellationToken);

        var causes = boundary.CleanupFailures.ToArray();
        fault.Armed = false;
        var state = await MySqlGraphRuntimeFacts.TryReadFinalCleanupTransactionStateAsync(
            scope.Lease,
            boundary,
            cancellationToken);

        await scope.CompensateAsync(primary, cancellationToken);

        // Assert
        Assert.Null(observed);
        Assert.Equal(2, causes.Length);
        Assert.Same(readFailure, causes[0]);
        Assert.Same(cleanupFailure, causes[1]);
        Assert.True(fault.Reader is { InnerDisposed: true });
        Assert.True(state is { Active: true });
        Assert.Equal(database.Name, state.Value.Database);
        Assert.Same(primary, boundary.PrimaryFailure);
        Assert.Equal(causes, boundary.CleanupFailures);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
