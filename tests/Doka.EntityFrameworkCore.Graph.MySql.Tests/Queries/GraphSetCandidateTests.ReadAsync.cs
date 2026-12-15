namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphSetCandidateTests
{
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task ReadAsync_NativeBasis_RejectsChangedHostTransactionAndReportsSessionDiscard(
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
            new GraphQueryOptions { MaxRetainedSearchStates = 100 },
            cancellationToken);

        var source = host
            .Set<NativeNode>()
            .AsNoTracking()
            .Where(row => row.GraphId == 7);

        Expression<Func<NativeNode, long>> id = row => row.Id;
        var relation = GraphQueryRelation.Create(source, id, [new GraphQueryOrder(id, false)]);
        var basis = await GraphQueryPageBasis<long>.TryOpenAsync(relation, read, cancellationToken)
            ?? throw new InvalidOperationException("The native Int64 result basis must qualify before this control.");

        await transaction.RollbackAsync(cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            await foreach (var row in basis
                .ReadAsync(new GraphPageRequest.Offset(0, 1), null, cancellationToken)

                // WHY: ReadAsync already receives the same token;
                // keep the enumeration cancellation contract explicit.
                // ReSharper disable once RedundantWithCancellation
                .WithCancellation(cancellationToken))
            {
                _ = row;
            }
        });

        var cleanup = await Record.ExceptionAsync(async () => await basis.DisposeAsync());

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.SessionChanged,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        var incomplete = Assert.IsType<AggregateException>(cleanup);
        var state = Assert.IsType<GraphQueryException>(incomplete.InnerExceptions[0]);
        Assert.Equal(GraphQueryFailureReason.CleanupRequiresHostAbort, state.Reason);
        Assert.Equal(true, state.Data["RequiresHostAbort"]);
        Assert.Equal(true, state.Data["RequiresSessionDiscard"]);
        Assert.Equal(0, read.Execution.RetainedRecords);
    }
}
