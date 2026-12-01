namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostDomainProtectionTests
{
    /// <summary>Retains every actual probe failure while releasing both real native owners.</summary>
    [Theory]
    [MemberData(nameof(FinalProbeFaultCases))]
    public async Task
        TryReadFinalCleanupTransactionStateAsync_FinalHealth_PreservesReadAndOrderedReaderCommandCleanupFailures(
            string target,
            string stage
        )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(HostGraph));
        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        var boundary = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        var readFailure = stage is "read-reader-command"
            ? new InvalidOperationException("Injected final native probe read failure.")
            : null;

        var readerFailure = stage is not "command"
            ? new IOException("Injected final native reader disposal failure.")
            : null;

        var commandFailure = new IOException("Injected final native command disposal failure.");
        DbCommand native = scope.Lease.NativeConnection.CreateCommand();
        native.Transaction = scope.Lease.NativeTransaction;
        native.CommandText = GraphNativeTransactionOracle.HealthSql(scope.Lease);
        var command = new NativeFaultCommand(native, readFailure, readerFailure, commandFailure);
        var primary = new InvalidOperationException("Original unrelated mutation failure.");
        boundary.RecordPrimary(primary);

        // Act
        var observed = await MySqlGraphRuntimeFacts.TryReadFinalCleanupTransactionStateAsync(
            scope.Lease,
            boundary,
            command,
            cancellationToken);

        var ordered = boundary.CleanupFailures.ToArray();
        var state = await MySqlGraphRuntimeFacts.TryReadFinalCleanupTransactionStateAsync(
            scope.Lease,
            boundary,
            cancellationToken);

        await scope.CompensateAsync(primary, cancellationToken);

        // Assert
        Assert.Null(observed);
        Assert.Equal(
            readFailure switch
            {
                null => true switch
                {
                    _ when readerFailure is null => 1,
                    _ => 2,
                },
                _ => 3,
            },
            ordered.Length);

        Assert.Same(readFailure ?? (Exception?)readerFailure ?? commandFailure, ordered[0]);
        Assert.Same(commandFailure, ordered[^1]);

        if (readFailure is not null)
        {
            Assert.Same(readerFailure, ordered[1]);
        }

        Assert.True(command.Executed);
        Assert.True(command.InnerDisposed);
        Assert.True(command.Reader is { InnerDisposed: true });
        Assert.True(state is { Active: true });
        Assert.Equal(database.Name, state.Value.Database);
        Assert.Same(primary, boundary.PrimaryFailure);
        Assert.Equal(ordered, boundary.CleanupFailures);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Rejects an officially ended original transaction even if its EF wrapper still references it.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task
        TryReadFinalCleanupTransactionStateAsync_FinalHealth_DoesNotReuseAnOfficiallyRolledBackNativeTransaction(
            string target
        )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(HostGraph));
        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        var boundary = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        var original = Assert.IsType<MySqlTransaction>(scope.Lease.NativeTransaction);
        var primary = new InvalidOperationException("Original mutation failure before native rollback.");
        boundary.RecordPrimary(primary);
        await original.RollbackAsync(cancellationToken);

        // Act
        var observed = await MySqlGraphRuntimeFacts.TryReadFinalCleanupTransactionStateAsync(
            scope.Lease,
            boundary,
            cancellationToken);

        var recorded = boundary.CleanupFailures.ToArray();
        await scope.CompensateAsync(primary, cancellationToken);

        // Assert
        Assert.Null(observed);
        Assert.IsType<GraphQueryException>(Assert.Single(recorded));
        Assert.Same(primary, boundary.PrimaryFailure);
        Assert.Same(original, host.GetDbTransaction());
        Assert.Null(original.Connection);
        Assert.False(boundary.FinalIdentityVerified);
        Assert.NotEmpty(boundary.CleanupFailures);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
