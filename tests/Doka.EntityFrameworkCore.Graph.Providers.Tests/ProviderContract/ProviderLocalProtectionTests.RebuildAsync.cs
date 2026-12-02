namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderLocalProtectionTests
{
    /// <summary>PostgreSQL maintenance waits on a live local lifecycle holder in the same graph scope.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task RebuildAsync_Rebuild_RespectsTheLocalLifecycleBoundary(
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

        await ChangeAsync(first, 1, "first", cancellationToken);

        if (!database.Target.IsPostgres)
        {
            await firstTransaction.CommitAsync(cancellationToken);
        }

        await using var secondTransaction = await second.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        // Act
        var rebuild = Scope(second, 1)
            .Maintenance()
            .RebuildAsync(waiterCancellation.Token);

        var blocked = false;

        if (database.Target.IsPostgres)
        {
            blocked = await ObserveAndReleaseAsync(
                observer,
                first,
                second,
                firstTransaction,
                rebuild,
                waiterCancellation,
                cancellationToken);
        }

        var receipt = await rebuild;
        var report = await Scope(second, 1)
            .Maintenance()
            .ValidateAsync(cancellationToken);

        // Assert
        Assert.Equal(database.Target.IsPostgres, blocked);
        Assert.Equal(GraphRebuildMode.WritePaused, receipt.Mode);
        Assert.True(report.IsValid);
        Assert.Same(secondTransaction, second.Database.CurrentTransaction);
    }
}
