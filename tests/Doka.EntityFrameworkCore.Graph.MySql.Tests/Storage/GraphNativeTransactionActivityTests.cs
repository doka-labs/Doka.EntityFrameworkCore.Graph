namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Separates genuine native transaction activity from an unchanged EF transaction wrapper.</summary>
public sealed class GraphNativeTransactionActivityTests
{
    private readonly GraphDatabaseFixture _fixture;

    public GraphNativeTransactionActivityTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Requires fresh activity after a raw native COMMIT while preserving family-specific evidence.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ReadTransactionStateAsync_NativeActivityObservation_RequiresTheActualTransaction(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = GraphBinding.Create(context, typeof(NativeDirectedGraph));
        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        await using var lease = await MySqlGraphSessionLease.OpenAsync(
            binding.Rental,
            execution,
            transaction,
            cancellationToken);

        (bool Active, string? Database) after = default;
        using var observed = database.Probe.Observe();

        // Act
        var before = await MySqlGraphRuntimeFacts.ReadTransactionStateAsync(lease, execution, cancellationToken);
        await using (var command = lease.NativeConnection.CreateCommand())
        {
            command.Transaction = (MySqlTransaction)lease.NativeTransaction!;
            command.CommandText = "COMMIT";
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        var failure = await Record.ExceptionAsync(async ()
            => after = await MySqlGraphRuntimeFacts.ReadTransactionStateAsync(lease, execution, cancellationToken));

        // Assert
        Assert.True(before.Active);
        Assert.Equal(database.Name, before.Database);
        Assert.Same(transaction, context.Database.CurrentTransaction);

        Assert.Null(failure);
        Assert.False(after.Active);
        Assert.Equal(database.Name, after.Database);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Never mistakes MySQL's autocommit-off transaction mode for native activity.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ReadTransactionStateAsync_AutocommitOff_CannotCreateAFalseActivityWitness(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        await context.Database.ExecuteSqlRawAsync("SET SESSION autocommit = 0", cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = GraphBinding.Create(context, typeof(NativeDirectedGraph));
        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        await using var lease = await MySqlGraphSessionLease.OpenAsync(
            binding.Rental,
            execution,
            transaction,
            cancellationToken);

        var mariaDb = lease.NativeConnection.ServerVersion.Contains("MariaDB", StringComparison.OrdinalIgnoreCase);
        (bool Active, string? Database) before = default;
        (bool Active, string? Database) after = default;
        using var observed = database.Probe.Observe();

        // Act
        var initialFailure = await Record.ExceptionAsync(async ()
            => before = await MySqlGraphRuntimeFacts.ReadTransactionStateAsync(lease, execution, cancellationToken));

        await using (var command = lease.NativeConnection.CreateCommand())
        {
            command.Transaction = (MySqlTransaction)lease.NativeTransaction!;
            command.CommandText = "COMMIT";
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        var finalFailure = await Record.ExceptionAsync(async ()
            => after = await MySqlGraphRuntimeFacts.ReadTransactionStateAsync(lease, execution, cancellationToken));

        // Assert
        if (mariaDb)
        {
            Assert.Null(initialFailure);
            Assert.Null(finalFailure);
            Assert.True(before.Active);
            Assert.False(after.Active);
            Assert.Equal(database.Name, before.Database);
            Assert.Equal(database.Name, after.Database);
        }
        else
        {
            Assert.Equal(
                GraphQueryFailureReason.QualificationUndetermined,
                Assert.IsType<GraphQueryException>(initialFailure)
                    .Reason);

            Assert.Equal(
                GraphQueryFailureReason.QualificationUndetermined,
                Assert.IsType<GraphQueryException>(finalFailure)
                    .Reason);
        }

        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
