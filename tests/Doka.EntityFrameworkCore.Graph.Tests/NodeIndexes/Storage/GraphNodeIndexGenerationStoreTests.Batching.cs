namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphNodeIndexGenerationStoreTests
{
    /// <summary>Native parameter authority bounds larger batches without retaining previous input pages.</summary>
    [Fact]
    public async Task WriteGenerationAsync_GenerationBatches_RespectNativeParametersAndRetainOnlyCurrentRows()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(
            new GraphQueryOptions { MaxRetainedSearchStates = 1024 },
            cancellationToken);

        var generation = Guid.NewGuid();
        var points = new GraphNodeIndexStoredNode<long>[257];

        // WHY: More than two maximum input pages exercise full-page and final partial-page ownership.
        for (var index = 0; index < points.Length; index++)
        {
            points[index] = Point(index, index + 1, index);
        }

        var executor = (IGraphNodeIndexReadExecutor)fixture.Context.GetService<GraphQueryExecutor>();
        var maximumParameters = executor.NodeIndexPlatform.WorkspaceDialect.MaximumParameters(fixture.Session);
        var metadata = fixture.Context.Model.FindEntityType(fixture.Tables.NodeEntityName)
            ?? throw new InvalidOperationException("The stored node metadata is missing.");

        var columns = metadata
            .GetProperties()
            .Count();

        // Act
        await fixture.Store.WriteGenerationAsync(generation, 0, points.Length, Rows(points), cancellationToken);
        var rows = await fixture
            .Context
            .Set<Dictionary<string, object>>(fixture.Tables.NodeEntityName)
            .CountAsync(cancellationToken);

        var final = await fixture.Store.ReadNodeAsync(generation, 256, cancellationToken);
        var peak = fixture.Session.Execution.PeakRetainedRecords;

        // Assert
        Assert.Equal(points.Length, rows);
        Assert.Equal(257, final!.Key);
        Assert.Equal(0, fixture.Session.Execution.RetainedRecords);
        Assert.True(peak is > 32 and <= 128);
        Assert.True(peak * columns <= maximumParameters);
    }

    /// <summary>Mid-buffer cancellation releases retained rows and caller rollback removes the staged prefix.</summary>
    [Fact]
    public async Task WriteGenerationAsync_GenerationBatchCancellation_ReleasesRowsAndHonorsHostRollback()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(
            new GraphQueryOptions { MaxRetainedSearchStates = 1024 },
            cancellationToken);

        using var cancellation = new CancellationTokenSource();
        await fixture.Transaction.CreateSavepointAsync("before_cancelled_batch", cancellationToken);
        var generation = Guid.NewGuid();
        var input = new GraphNodeIndexStreams<GraphNodeIndexStoredNode<long>>(Input());

        // Act
        var failure = await Record.ExceptionAsync(async () =>
            await fixture.Store.WriteGenerationAsync(generation, 0, 257, input, cancellation.Token));

        var retainedAfterFailure = fixture.Session.Execution.RetainedRecords;
        await fixture.Transaction.RollbackToSavepointAsync("before_cancelled_batch", cancellationToken);
        var generations = await GenerationIdsAsync(fixture, cancellationToken);
        var rows = await fixture
            .Context
            .Set<Dictionary<string, object>>(fixture.Tables.NodeEntityName)
            .CountAsync(cancellationToken);

        // Assert
        Assert.IsType<OperationCanceledException>(failure, exactMatch: false);
        Assert.Equal(0, retainedAfterFailure);
        Assert.Empty(generations);
        Assert.Equal(0, rows);

        return;

        IEnumerable<GraphNodeIndexStoredNode<long>> Input()
        {
            // WHY: Cancellation occurs after actual rows were retained, rather than before input execution.
            for (var index = 0; index < 257; index++)
            {
                if (index is 50)
                {
                    // WHY: WriteGenerationAsync fully consumes or disposes this input before the CTS using ends.
                    // ReSharper disable once AccessToDisposedClosure
                    cancellation.Cancel();
                }

                yield return Point(index, index + 1, index);
            }
        }
    }
}
