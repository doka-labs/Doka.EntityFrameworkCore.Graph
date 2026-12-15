namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphSetCandidateTests
{
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task TryOpenAsync_NativeBasisBudgetFailure_ReleasesBothOwnerAndActualStoredCopy(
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

        await GraphDirectReadTests.SeedLiteralAsync(database, cancellationToken);
        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await using var read = ReadContext(
            host,
            new GraphQueryOptions { MaxRetainedSearchStates = 4 },
            cancellationToken);

        var source = host
            .Set<NativeNode>()
            .AsNoTracking()
            .Where(row => row.GraphId == 7);

        Expression<Func<NativeNode, long>> id = row => row.Id;
        var relation = GraphQueryRelation.Create(source, id, [new GraphQueryOrder(id, false)]);

        // Act
        var failure = await Record.ExceptionAsync(async ()
            => await GraphQueryPageBasis<long>.TryOpenAsync(relation, read, cancellationToken));

        var retained = read.Execution.RetainedRecords;
        var ordinaryCount = await source.LongCountAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphBudgetKind.RetainedSearchStates,
            Assert.IsType<GraphBudgetExceededException>(failure)
                .Budget);

        Assert.Equal(0, retained);
        Assert.Equal(6L, ordinaryCount);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }
}
