namespace Doka.Graph.Providers.Tests;

/// <summary>Checks independently requested Delta limits against actual native relation capture.</summary>
public sealed class ProviderDeltaBudgetTests
{
    private readonly ProviderDatabaseFixture _fixture;

    public ProviderDeltaBudgetTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>An empty net change does not remove the work required to establish its initial relation.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ExecuteAsync_ZeroTransitionDeltaBudget_RejectsNonemptyCaptureBeforeAnUnchangedGroup(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(
            database,
            host,
            cancellationToken,
            ProviderSeed.Edge(11, 1, 2),
            ProviderSeed.Edge(12, 2, 4));

        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var writer = ProviderSeed.Writer(host);
        var delta = writer
            .ReachabilityDelta()
            .Sources(node => node.Key == 1)
            .WithQueryOptions(new GraphQueryOptions { MaxExaminedTransitions = 0 });

        var workCalls = 0;
        var consumeCalls = 0;

        // Act
        var failure = await Record.ExceptionAsync(() => writer
            .WithReachabilityDelta(delta)
            .ExecuteAsync(
                (_, _) =>
                {
                    workCalls++;

                    return Task.CompletedTask;
                },
                (_, _) =>
                {
                    consumeCalls++;

                    return Task.CompletedTask;
                },
                cancellationToken));

        var stored = await host
            .Edges
            .AsNoTracking()
            .OrderBy(edge => edge.Id)
            .Select(edge => edge.Id)
            .ToListAsync(cancellationToken);

        var recovered = await ProviderSeed
            .Scope(host)
            .ReachableFrom(1)
            .OrderBy(node => node.Key)
            .Select(node => node.Key)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphBudgetKind.ExaminedTransitions,
            Assert.IsType<GraphBudgetExceededException>(failure)
                .Budget);

        Assert.Equal(0, workCalls);
        Assert.Equal(0, consumeCalls);
        Assert.Equal(new long[] { 11, 12 }, stored);
        Assert.Equal(new long[] { 2, 4 }, recovered);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
    }
}
