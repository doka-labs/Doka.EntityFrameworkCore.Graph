namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderLocalProtectionTests
{
    /// <summary>
    /// PostgreSQL local writes progress in distinct scopes while the first Host transaction stays open.
    /// </summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ChangeAsync_Local_ChangesPreserveIndependentGraphScopes(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await SeedAsync(database, cancellationToken);
        await using var first = Create(database);
        await using var second = Create(database);
        await using var observer = Create(database);
        using var waiterCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        await using var firstTransaction = await first.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        // Act
        var firstChange = await ChangeAsync(first, 1, "first", cancellationToken);

        // WHY: SQLite's qualified single-writer profile deliberately serializes writers. Only the
        // selected PostgreSQL profile promises independent local progress before the first commit.
        if (!database.Target.IsPostgres)
        {
            await firstTransaction.CommitAsync(cancellationToken);
        }

        await using var secondTransaction = await second.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var secondChange = ChangeAsync(second, 2, "second", waiterCancellation.Token);
        var blocked = false;

        if (database.Target.IsPostgres)
        {
            blocked = await ObserveAndReleaseAsync(
                observer,
                first,
                second,
                firstTransaction,
                secondChange,
                waiterCancellation,
                cancellationToken);
        }

        var secondReceipt = await secondChange;
        var stored = await second
            .Set<LocalEdge>()
            .AsNoTracking()
            .Where(row => row.GraphId == 2)
            .Select(row => row.Label)
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphChangeOutcome.Changed, firstChange.Outcome);
        Assert.False(blocked);
        Assert.Equal(GraphChangeOutcome.Changed, secondReceipt.Outcome);
        Assert.Equal("second", stored);
        Assert.Empty(second.ChangeTracker.Entries());
        Assert.Same(secondTransaction, second.Database.CurrentTransaction);
    }
}
