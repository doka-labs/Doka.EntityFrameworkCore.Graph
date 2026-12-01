namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostDomainProtectionTests
{
    /// <summary>Observes a real wrong route without weakening forward address validation.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ExecuteNonQueryAsync_FinalHealth_ReadsRawUSEOnTheSameTransactionBeforeRejectingItsAddress(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        var fault = new CatalogReaderFault(
            new InvalidOperationException("Unexpected EF health callback."),
            new IOException("Unexpected EF health reader cleanup."));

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

        var original = scope.Lease.NativeTransaction;
        var thread = scope.Lease.NativeConnection.ServerThread;
        await using var route = scope.Lease.NativeConnection.CreateCommand();
        route.Transaction = Assert.IsType<MySqlTransaction>(original);
        route.CommandText = "USE information_schema";
        fault.Prefix = GraphNativeTransactionOracle.HealthSql(scope.Lease);
        fault.Armed = true;

        // Act
        await route.ExecuteNonQueryAsync(cancellationToken);
        var state = await MySqlGraphRuntimeFacts.TryReadFinalCleanupTransactionStateAsync(
            scope.Lease,
            boundary,
            cancellationToken);

        var witness = await MySqlGraphMutationWitness.CaptureAsync(scope, cancellationToken)
            ?? throw new InvalidOperationException("The original native epoch has no usable cleanup witness.");

        // WHY: Record.Exception invokes this check synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var forward = Record.Exception(() => scope.Lease.ValidateNativeTransaction());
        route.CommandText = $$"""USE `{{database.Name}}`""";
        await route.ExecuteNonQueryAsync(cancellationToken);
        fault.Armed = false;
        await scope.CompensateAsync(new InvalidOperationException("End real routing control."), cancellationToken);

        // Assert
        Assert.True(state is { Active: true });
        Assert.Equal("information_schema", state.Value.Database);
        Assert.True(witness.Active);
        Assert.NotNull(witness.AddressFailure);
        Assert.Same(original, scope.Lease.NativeTransaction);
        Assert.Same(original, host.GetDbTransaction());
        Assert.Equal(thread, scope.Lease.NativeConnection.ServerThread);
        Assert.IsType<GraphQueryException>(forward);
        Assert.Null(fault.Reader);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
