namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderVolatileProjectedInputTests
{
    /// <summary>Captures every source row when the original native projection contains only client constants.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ToListAsync_ConstantOnlyInput_PreservesMultiplicityWithoutAnOriginalScalarProjection(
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

        var supplied = GraphValue.Specified(new VolatilePayload(0.25d, 0.25d));
        var inputs = host.Inputs.Select(row => new GraphDataInput<NamedEdgeInput<long, long>, VolatilePayload>(
            new NamedEdgeInput<long, long>(401L, new EdgeInput<long>(1, 2)),
            supplied));

        var operation = host
            .Graph<VolatileGraph>()
            .InGraph(1L)
            .Structural()
            .Mutations()
            .WithData(VolatileGraph.Payload)
            .AddNamedEdgesFrom(inputs);

        // Act
        var ordinary = await inputs.ToListAsync(cancellationToken);
        var receipt = await operation.ExecuteAsync(cancellationToken);
        var stored = await host
            .Edges
            .AsNoTracking()
            .Select(row => new
            {
                row.Id,
                row.Source,
                row.Target,
                row.FirstSample,
                row.SameSample,
            })
            .ToListAsync(cancellationToken);

        var privateTables = await CountInputTablesAsync(host, database.Target, cancellationToken);

        // Assert
        Assert.Equal(InputCount, ordinary.Count);
        Assert.Equal(new GraphAddBatchReceipt(1, InputCount - 1), receipt);
        var edge = Assert.Single(stored);
        Assert.Equal(401L, edge.Id);
        Assert.Equal(1L, edge.Source);
        Assert.Equal(2L, edge.Target);
        Assert.Equal(0.25d, edge.FirstSample);
        Assert.Equal(edge.FirstSample, edge.SameSample);
        Assert.Equal(0L, privateTables);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    /// <summary>Retains typed source construction when metadata tags follow the public input projection.</summary>
    [Theory]
    [MemberData(nameof(TagCases))]
    public async Task ToListAsync_TagsAfterInputProjection_PreserveNativeValuesAndPrivateCleanup(
        string target,
        bool callSite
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

        var source = VolatileInputs(host);
        var inputs = callSite
            ? source.TagWithCallSite()
            : source.TagWith("public-tag-after-input-projection");

        var operation = host
            .Graph<VolatileGraph>()
            .InGraph(1L)
            .Structural()
            .Mutations()
            .WithData(VolatileGraph.Payload)
            .AddNamedEdgesFrom(inputs);

        // Act
        var oracle = await inputs.ToListAsync(cancellationToken);
        var receipt = await operation.ExecuteAsync(cancellationToken);
        var stored = await host
            .Edges
            .AsNoTracking()
            .OrderBy(row => row.Id)
            .Select(row => new VolatilePayload(row.FirstSample, row.SameSample))
            .ToListAsync(cancellationToken);

        var privateTables = await CountInputTablesAsync(host, database.Target, cancellationToken);

        // Assert
        Assert.Equal(InputCount, oracle.Count);
        Assert.All(oracle, row => Assert.Equal(row.Data.Value.FirstSample, row.Data.Value.SameSample));
        Assert.Equal(new GraphAddBatchReceipt(InputCount, 0), receipt);
        Assert.Equal(InputCount, stored.Count);
        Assert.All(stored, row => Assert.Equal(row.FirstSample, row.SameSample));
        Assert.Equal(0L, privateTables);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
    }
}
