namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderVolatileProjectedInputTests
{
    /// <summary>Refreshes constant tuple parameters when the same native input query reuses its plan.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ExecuteAsync_CachedConstantInput_UsesCurrentKeyAndPayloadWithoutRetainingPreviousRequest(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = database.CreateContext<VolatileContext>(options => new VolatileContext(options));
        await PrepareAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        long key = 401;
        var supplied = GraphValue.Specified(new VolatilePayload(0.125d, 0.125d));
        var inputs = host.Inputs.Select(row => new GraphDataInput<NamedEdgeInput<long, long>, VolatilePayload>(

            // WHY: Inputs intentionally change only between fully awaited executions to verify fresh parameter capture.
            // ReSharper disable once AccessToModifiedClosure
            new NamedEdgeInput<long, long>(key, new EdgeInput<long>(1, 2)),

            // WHY: Inputs intentionally change only between fully awaited executions to verify fresh parameter capture.
            // ReSharper disable once AccessToModifiedClosure
            supplied));

        var operation = host
            .Graph<VolatileGraph>()
            .InGraph(1L)
            .Structural()
            .Mutations()
            .WithData(VolatileGraph.Payload)
            .AddNamedEdgesFrom(inputs);

        var first = await operation.ExecuteAsync(cancellationToken);
        key = 402;
        supplied = GraphValue.Specified(new VolatilePayload(0.25d, 0.25d));

        // Act
        var second = await operation.ExecuteAsync(cancellationToken);
        var stored = await host
            .Edges
            .AsNoTracking()
            .OrderBy(row => row.Id)
            .Select(row => new
            {
                row.Id,
                row.FirstSample,
                row.SameSample,
            })
            .ToListAsync(cancellationToken);

        var privateTables = await CountInputTablesAsync(host, database.Target, cancellationToken);

        // Assert
        Assert.Equal(new GraphAddBatchReceipt(1, InputCount - 1), first);
        Assert.Equal(new GraphAddBatchReceipt(1, InputCount - 1), second);
        Assert.Equal(new long[] { 401, 402 }, stored.Select(row => row.Id));
        Assert.Equal(s_expectedProviderVolatileProjectedInput1, stored.Select(row => row.FirstSample));
        Assert.All(stored, row => Assert.Equal(row.FirstSample, row.SameSample));
        Assert.Equal(0L, privateTables);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
    }
}
