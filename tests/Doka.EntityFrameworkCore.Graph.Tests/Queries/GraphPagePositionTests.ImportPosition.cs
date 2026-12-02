namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphPagePositionTests
{
    [Fact]
    public async Task ImportPosition_UnsupportedQueryBinding_FailsImportAndOffsetPageBeforeOpen()
    {
        // Arrange
        var rows = new long[] { 1 }.AsQueryable();
        Expression<Func<long, long>> key = row => row;
        var relation = GraphQueryRelation.Create(rows, key, [new GraphQueryOrder(key, false)]);
        var input = new ThrowingSequence();
        Expression<Func<IEnumerable<long>>> expression = () => input;
        var opens = 0;
        var plan = new GraphQueryPlan<long>(
            new GraphQueryOptions(),
            relation,
            rows.Provider,
            "unsupported-binding",
            [expression],
            () => { },
            _ => GraphSupport.Supported,
            (_, _) =>
            {
                opens++;

                return ValueTask.FromResult(relation);
            },
            describe: () => relation);

        var query = new GraphQuery<long>(plan);

        // Act
        var import = Record.Exception(() => query.ImportPosition(ReadOnlyMemory<byte>.Empty));
        var page = await Record.ExceptionAsync(() => query.ToPageAsync(
            new GraphPageRequest.Offset(0, 1),
            TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.UnsupportedCombination,
            Assert.IsType<GraphQueryException>(import)
                .Reason);

        Assert.Equal(
            GraphQueryFailureReason.UnsupportedCombination,
            Assert.IsType<GraphQueryException>(page)
                .Reason);

        Assert.Equal(0, opens);
        Assert.Equal(0, input.Moves);
    }
}
