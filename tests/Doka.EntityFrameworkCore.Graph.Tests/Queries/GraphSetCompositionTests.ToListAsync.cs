namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphSetCompositionTests
{
    [Theory]
    [InlineData(SetQueryOperation.List)]
    [InlineData(SetQueryOperation.Explore)]
    [InlineData(SetQueryOperation.Any)]
    [InlineData(SetQueryOperation.Count)]
    [InlineData(SetQueryOperation.Stream)]
    [InlineData(SetQueryOperation.Page)]
    [InlineData(SetQueryOperation.ExplorePage)]
    public async Task ToListAsync_CanceledTerminals_DoNotValidateDescribeOrOpenAFailingRead(
        SetQueryOperation operation
    )
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        var rows = s_indices1.AsQueryable();
        var validations = 0;
        var descriptions = 0;
        var opens = 0;
        var metadataFailure = new InvalidOperationException("Metadata must not run after pre-cancellation.");
        var plan = new GraphQueryPlan<int>(
            new GraphQueryOptions(),
            rows,
            rows.Provider,
            "cancelled-metadata",
            [],
            () => validations++,
            _ => GraphSupport.Supported,
            (_, _) =>
            {
                opens++;

                throw metadataFailure;
            },
            describe: () =>
            {
                descriptions++;

                throw metadataFailure;
            });

        var query = new GraphQuery<int>(plan);

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            switch (operation)
            {
                case SetQueryOperation.List:
                    await query.ToListAsync(cancellation.Token);
                    break;
                case SetQueryOperation.Explore:
                    await query.ExploreAsync(cancellation.Token);
                    break;
                case SetQueryOperation.Any:
                    await query.AnyAsync(cancellation.Token);
                    break;
                case SetQueryOperation.Count:
                    await query.LongCountAsync(cancellation.Token);
                    break;
                case SetQueryOperation.Stream:
                    await foreach (var _ in query
                        .AsAsyncEnumerable(cancellation.Token)

                        // WHY: AsAsyncEnumerable already receives the same token;
                        // keep the enumeration cancellation contract explicit.
                        // ReSharper disable once RedundantWithCancellation
                        .WithCancellation(cancellation.Token))
                    {
                        Assert.Fail("A canceled stream must not produce output.");
                    }

                    break;
                case SetQueryOperation.Page:
                    await query.ToPageAsync(new GraphPageRequest.Offset(0, 1), cancellation.Token);
                    break;
                case SetQueryOperation.ExplorePage:
                    await query.ExplorePageAsync(new GraphPageRequest.Offset(0, 1), cancellation.Token);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(operation));
            }
        });

        // Assert
        var canceled = Assert.IsType<OperationCanceledException>(failure, exactMatch: false);
        Assert.Equal(cancellation.Token, canceled.CancellationToken);
        Assert.Equal(0, validations);
        Assert.Equal(0, descriptions);
        Assert.Equal(0, opens);
    }
}
