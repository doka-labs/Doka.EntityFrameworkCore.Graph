namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphNodeIndexGenerationStoreTests
{
    /// <summary>Reaps bounded pages while preserving interspersed pinned generations and the active owner.</summary>
    [Fact]
    public async Task PruneObsoleteAsync_Pruning_PreservesPinsWithoutSkippingUnretainedGenerations()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(
            new GraphQueryOptions { MaxRetainedSearchStates = 8 },
            cancellationToken);

        var generations = await PopulateAsync(fixture.Store, 75, cancellationToken);
        var active = generations[^1];
        var pins = generations
            .Where((_, index) => index % 7 is 0)
            .ToHashSet();

        // Act
        await fixture.Store.PruneObsoleteAsync(pins.Contains, cancellationToken);
        var remaining = await GenerationIdsAsync(fixture, cancellationToken);
        var stillActive = await fixture.Store.ReadActiveAsync(cancellationToken);

        // Assert
        Assert.Equal(
            pins
                .Append(active)
                .Distinct()
                .Order(),
            remaining.Order());

        Assert.Equal(active, stillActive!.Generation);
        Assert.Equal(0, fixture.Session.Execution.RetainedRecords);
        Assert.True(fixture.Session.Execution.PeakRetainedRecords <= 8);
    }

    /// <summary>A subsequent publication reaps generations whose readers have since been released.</summary>
    [Fact]
    public async Task WriteGenerationAsync_ReleasedPins_AreReapedOnTheNextPublication()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(cancellationToken);
        var generations = await PopulateAsync(fixture.Store, 4, cancellationToken);
        var pinned = generations[0];
        await fixture.Store.PruneObsoleteAsync(generation => generation == pinned, cancellationToken);
        var replacement = Guid.NewGuid();

        // Act
        await fixture.Store.WriteGenerationAsync(replacement, null, 0, Rows(), cancellationToken);
        await fixture.Store.TryPublishAsync(generations[^1], replacement, cancellationToken);
        await fixture.Store.PruneObsoleteAsync(static _ => false, cancellationToken);
        var remaining = await GenerationIdsAsync(fixture, cancellationToken);

        // Assert
        Assert.Equal([replacement], remaining);
    }

    /// <summary>Publication and retirement both roll back to the caller's existing savepoint.</summary>
    [Fact]
    public async Task WriteGenerationAsync_PruningAndPublication_RollBackTogether()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(cancellationToken);
        var generations = await PopulateAsync(fixture.Store, 3, cancellationToken);
        await fixture.Transaction.CreateSavepointAsync("before_publication", cancellationToken);
        var replacement = Guid.NewGuid();

        // Act
        await fixture.Store.WriteGenerationAsync(replacement, null, 0, Rows(), cancellationToken);
        await fixture.Store.TryPublishAsync(generations[^1], replacement, cancellationToken);
        await fixture.Store.PruneObsoleteAsync(static _ => false, cancellationToken);
        await fixture.Transaction.RollbackToSavepointAsync("before_publication", cancellationToken);
        var remaining = await GenerationIdsAsync(fixture, cancellationToken);
        var active = await fixture.Store.ReadActiveAsync(cancellationToken);

        // Assert
        Assert.Equal(generations.Order(), remaining.Order());
        Assert.Equal(generations[^1], active!.Generation);
    }

    /// <summary>Retirement is graph-scoped and cancellation cannot leak a bounded batch reservation.</summary>
    [Fact]
    public async Task PruneObsoleteAsync_Pruning_DoesNotCrossGraphScopesAndReleasesCancelledBatch()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(
            new GraphQueryOptions { MaxRetainedSearchStates = 8 },
            cancellationToken);

        var generations = await PopulateAsync(fixture.Store, 5, cancellationToken);
        var other = new GraphNodeIndexGenerationStore<long>(
            fixture.Binding,
            fixture.Index,
            GraphInstanceKey.Of(2),
            fixture.Session);

        var otherGenerations = await PopulateAsync(other, 3, cancellationToken);
        using var cancellation = new CancellationTokenSource();

        // Act
        var failure = await Record.ExceptionAsync(async () => await fixture.Store.PruneObsoleteAsync(
            _ =>
            {
                cancellation.Cancel();

                return true;
            },
            cancellation.Token));

        await fixture.Store.PruneObsoleteAsync(static _ => false, cancellationToken);
        var all = await GenerationIdsAsync(fixture, cancellationToken);
        var otherActive = await other.ReadActiveAsync(cancellationToken);

        // Assert
        Assert.IsType<OperationCanceledException>(failure, exactMatch: false);
        Assert.Equal(
            otherGenerations
                .Append(generations[^1])
                .Order(),
            all.Order());

        Assert.Equal(otherGenerations[^1], otherActive!.Generation);
        Assert.Equal(0, fixture.Session.Execution.RetainedRecords);
    }

    /// <summary>The native bounded reader excludes its active generation and rejects oversized batches.</summary>
    [Fact]
    public async Task ReadObsoleteGenerationsAsync_ObsoleteReader_IsBoundedAndUsesStableNativePages()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(cancellationToken);
        var generations = await PopulateAsync(fixture.Store, 68, cancellationToken);
        var active = generations[^1];

        // Act
        var first = await fixture.Store.ReadObsoleteGenerationsAsync(active, 0, 32, cancellationToken);
        var second = await fixture.Store.ReadObsoleteGenerationsAsync(active, 32, 32, cancellationToken);
        var third = await fixture.Store.ReadObsoleteGenerationsAsync(active, 64, 32, cancellationToken);
        var oversized = await Record.ExceptionAsync(async () =>
            await fixture.Store.ReadObsoleteGenerationsAsync(active, 0, 33, cancellationToken));

        // Assert
        Assert.Equal(32, first.Count);
        Assert.Equal(32, second.Count);
        Assert.Equal(3, third.Count);
        Assert.Equal(
            generations
                .Where(generation => generation != active)
                .Order(),
            first
                .Concat(second)
                .Concat(third)
                .Order());

        Assert.IsType<ArgumentOutOfRangeException>(oversized);
    }

    private static async Task<Guid[]> PopulateAsync(
        GraphNodeIndexGenerationStore<long> store,
        int count,
        CancellationToken cancellationToken
    )
    {
        var generations = new Guid[count];
        Guid? active = null;

        // WHY: Build actual independent generations so native paging observes more than two complete batches.
        for (var index = 0; index < generations.Length; index++)
        {
            var generation = Guid.NewGuid();
            await store.WriteGenerationAsync(generation, null, 0, Rows(), cancellationToken);
            await store.TryPublishAsync(active, generation, cancellationToken);
            generations[index] = generation;
            active = generation;
        }

        return generations;
    }

    private static async Task<Guid[]> GenerationIdsAsync(
        Fixture fixture,
        CancellationToken cancellationToken
    ) => await fixture
        .Context
        .Set<Dictionary<string, object>>(fixture.Tables.GenerationEntityName)
        .AsNoTracking()
        .Select(row => EF.Property<Guid>(row, "Generation"))
        .ToArrayAsync(cancellationToken);
}
