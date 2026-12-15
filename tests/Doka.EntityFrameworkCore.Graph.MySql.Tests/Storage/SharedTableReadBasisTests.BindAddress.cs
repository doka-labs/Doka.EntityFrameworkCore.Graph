namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class SharedTableReadBasisTests
{
    /// <summary>Keeps every physical PK coordinate and the separately requested graph scope.</summary>
    [Theory]
    [MemberData(nameof(PointCases))]
    public async Task BindAddress_CompleteNativePoints_PreserveCollationAndGraphScope(
        string target,
        string point
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, false, false, false, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(SharedGraph));
        var source = binding.Descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Edge);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 4096 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        var locator = MySqlGraphSourceQuery.Locator(source);
        List<long> ids = [];

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var current = MySqlGraphWriterSourceQuery.BindAddress(
                frame,
                source,
                GraphInstanceKey.Of(7L),
                point is "partial"
                    ? [locator[0]]
                    : locator,
                point is "partial"
                    ? ["alpha"]
                    :
                    [
                        "alpha", point is "foreign-graph"
                            ? 106L
                            : 101L,
                    ],
                MySqlGraphWriterLock.Share);

            using var rows = await current.ReadAsync(execution, 1, cancellationToken);

            if (rows is not null)
            {
                ids.AddRange(
                    rows.Rows.Select(row => (long)current.Value(
                        row,
                        source.Metadata.FindProperty(nameof(Detail.Id))!)!));
            }
        });

        if (failure is null)
        {
            await frame.CompleteAsync(cancellationToken);
        }
        else
        {
            await frame.CompensateAsync(failure, CancellationToken.None);
        }

        // Assert
        if (point is "partial")
        {
            Assert.IsType<GraphQueryException>(failure);
        }
        else
        {
            Assert.Null(failure);
        }

        Assert.Equal(
            point is "native-ci"
                ? [11L]
                : Array.Empty<long>(),
            ids);

        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(context.ChangeTracker.Entries());
    }
}
