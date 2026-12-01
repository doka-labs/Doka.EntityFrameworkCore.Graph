namespace Doka.Graph.Consumer.Tests;

public sealed partial class PublicMutationContractTests
{
    /// <summary>Retains exact input correlation with native generated identities and bounded result lifetime.</summary>
    [Theory]
    [MemberData(nameof(Sources))]
    public async Task ExecuteWithReferencesAsync_TypedCorrelatedCreation_ProjectsActualReturnedReferences(
        string target,
        int source
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeScim: false);
        await using var host =
            database.CreateContext<PublicContractContext>(options => new PublicContractContext(options));

        await SeedAsync(host, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var writer = Writer(host)
            .WithData(PublicContractContext.EdgeData);

        var query = host
            .Inputs
            .OrderByDescending(row => row.Id)
            .Select(row =>
                new CorrelatedEdgeInput<GraphDataInput<EdgeInput<long>, ContractData>, string>(
                    row.Correlation,
                    new GraphDataInput<EdgeInput<long>, ContractData>(
                        new EdgeInput<long>(row.Source, row.Target),
                        GraphValue.Specified(new ContractData(row.Label, row.Weight)))));

        var rows = await query.ToListAsync(cancellationToken);
        var operation = source switch
        {
            0 => writer.CreateCorrelatedEdges(rows),
            1 => writer.CreateCorrelatedEdges(Stream(rows, cancellationToken)),
            _ => writer.CreateCorrelatedEdgesFrom(query),
        };

        GraphEffectSet<GraphCreatedEdge<long, long, Guid, string>>? borrowed = null;
        List<CreatedProjection> owned = [];
        long selectedCount = -1;

        // Act
        var receipt = await operation.ExecuteWithReferencesAsync(
            async (references, callbackCancellationToken) =>
            {
                borrowed = references;
                selectedCount = await references
                    .Where(row => row.Correlation == "input-first")
                    .LongCountAsync(callbackCancellationToken);

                owned = await references
                    .Select(row => new CreatedProjection(row.Correlation, row.Edge.Key))
                    .ToListAsync(callbackCancellationToken);
            },
            cancellationToken);

        var expired = await Record.ExceptionAsync(() => borrowed!.LongCountAsync(cancellationToken));
        var stored = await host
            .Edges
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(new GraphCreateBatchReceipt(2), receipt);
        Assert.Equal(1L, selectedCount);
        Assert.Equal(2, owned.Count);
        Assert.Equal(
            GraphErrorCode.LifetimeExpired,
            Assert.IsType<GraphException>(expired)
                .Code);

        Assert.All(
            owned,
            created => Assert.Equal(
                created.Correlation == "input-first"
                    ? "first"
                    : "second",
                stored.Single(edge => edge.Key == created.Key)
                    .Label));

        Assert.Equal(
            2,
            owned
                .Select(row => row.Key)
                .Distinct()
                .Count());

        Assert.Empty(host.ChangeTracker.Entries());
    }

    /// <summary>Plain correlated sources publish exact generated identities without a mapped data role.</summary>
    [Theory]
    [MemberData(nameof(Sources))]
    public async Task ExecuteWithReferencesAsync_CorrelatedCreationWithoutData_KeepsExactInputAssociation(
        string target,
        int source
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeScim: false);
        await using var host =
            database.CreateContext<PublicContractContext>(options => new PublicContractContext(options));

        await SeedAsync(host, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var writer = Writer(host);
        var query = host
            .Inputs
            .OrderByDescending(row => row.Id)
            .Select(row =>
                new CorrelatedEdgeInput<EdgeInput<long>, string>(
                    row.Correlation,
                    new EdgeInput<long>(
                        row.Source,
                        row.Id == 1
                            ? 2
                            : 3)));

        var rows = await query.ToListAsync(cancellationToken);
        var operation = source switch
        {
            0 => writer.CreateCorrelatedEdges(rows),
            1 => writer.CreateCorrelatedEdges(Stream(rows, cancellationToken)),
            _ => writer.CreateCorrelatedEdgesFrom(query),
        };

        List<CreatedProjection> owned = [];

        // Act
        var receipt = await operation.ExecuteWithReferencesAsync(
            async (references, callbackCancellationToken) =>
            {
                owned = await references
                    .Select(row => new CreatedProjection(row.Correlation, row.Edge.Key))
                    .ToListAsync(callbackCancellationToken);
            },
            cancellationToken);

        var stored = await host
            .Edges
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(new GraphCreateBatchReceipt(2), receipt);
        Assert.Equal(2, owned.Count);
        Assert.All(
            owned,
            created => Assert.Equal(
                created.Correlation == "input-first"
                    ? 2L
                    : 3L,
                stored.Single(edge => edge.Key == created.Key)
                    .Target));
    }
}
