namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderVolatileProjectedInputTests
{
    /// <summary>Reuses the same sampled native value in both logical payload fields of each input row.</summary>
    [Theory]
    [MemberData(nameof(ProjectionCases))]
    public async Task ToQueryString_SharedNativeVolatileProjection_RetainsOneSamplePerOriginalInputRow(
        string target,
        bool cached
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = database.CreateContext<VolatileContext>(options => new VolatileContext(
            new DbContextOptionsBuilder<VolatileContext>(options)
                .AddInterceptors(new NativeProjectionDiagnostics(_output))
                .LogTo(
                    message => _output.WriteLine(message),
                    [CoreEventId.QueryExecutionPlanned])
                .Options));

        await host.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        host.Nodes.AddRange(new VolatileNode { Id = 1 }, new VolatileNode { Id = 2 });

        for (var index = 0; index < InputCount; index++)
        {
            host.Inputs.Add(new VolatileSeed { Id = index + 1 });
        }

        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        host.ChangeTracker.Clear();
        long edgeOffset = cached
            ? 100
            : 0;

        var sampled = host
            .Inputs
            .OrderBy(row => row.Id)
            .Select(row => new
            {
                row.Id,
                Sample = EF.Functions.Random(),
            });

        var inputs = sampled.Select(row => new GraphDataInput<NamedEdgeInput<long, long>, VolatilePayload>(

            // WHY: Inputs intentionally change only between fully awaited executions to verify fresh parameter capture.
            // ReSharper disable once AccessToModifiedClosure
            new NamedEdgeInput<long, long>(row.Id + edgeOffset, new EdgeInput<long>(1, 2)),
            GraphValue.Specified(new VolatilePayload(row.Sample, row.Sample))));

        var operation = host
            .Graph<VolatileGraph>()
            .InGraph(1L)
            .Structural()
            .Mutations()
            .WithData(VolatileGraph.Payload)
            .AddNamedEdgesFrom(inputs);

        if (cached)
        {
            _ = await operation.ExecuteAsync(cancellationToken);
            edgeOffset = 0;
        }

        // Act
        var ordinarySql = inputs.ToQueryString();
        var ordinary = await inputs.ToListAsync(cancellationToken);
        var receipt = await operation.ExecuteAsync(cancellationToken);
        var stored = await host
            .Edges
            .AsNoTracking()
            .Where(row => row.Id <= InputCount)
            .OrderBy(row => row.Id)
            .Select(row => new VolatilePayload(row.FirstSample, row.SameSample))
            .ToListAsync(cancellationToken);

        var privateTables = await CountInputTablesAsync(host, database.Target, cancellationToken);
        _output.WriteLine("Ordinary EF source SQL:\n{0}", ordinarySql);

        // Assert
        Assert.Equal(InputCount, ordinary.Count);
        Assert.All(ordinary, row => Assert.Equal(row.Data.Value.FirstSample, row.Data.Value.SameSample));
        Assert.Equal(new GraphAddBatchReceipt(InputCount, 0), receipt);
        Assert.Equal(InputCount, stored.Count);
        Assert.Equal(0L, privateTables);
        Assert.All(stored, row => Assert.Equal(row.FirstSample, row.SameSample));
        Assert.All(stored, row => Assert.InRange(row.FirstSample, 0d, 1d));
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
    }
}
