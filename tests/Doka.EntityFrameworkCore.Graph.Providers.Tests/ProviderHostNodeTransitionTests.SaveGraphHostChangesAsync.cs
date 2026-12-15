namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderHostNodeTransitionTests
{
    /// <summary>A mutable Host alias can move a canonical compact key without becoming an EF Added entry.</summary>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Cases))]
    public async Task
        SaveGraphHostChangesAsync_CanonicalNodeMovement_UpdatesRetainedCompactGenerationsAndPreservesRollback(
            string target,
            string scenario
        )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var state = await ArrangeAsync(target, 3, cancellationToken);
        await using var transaction = await state.Host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        await Scope(state.Host)
            .Maintenance()
            .RebuildAsync(cancellationToken);

        var node = await state
            .Host
            .Set<Writer>()
            .SingleAsync(row => row.StorageId == 1, cancellationToken);

        node.CanonicalId = 2001;

        if (scenario == "joint-edge")
        {
            (await state
                .Host
                .Set<Edge>()
                .SingleAsync(row => row.Id == 11, cancellationToken)).Label = "first-owner";

            (await state
                .Host
                .Set<Edge>()
                .SingleAsync(row => row.Id == 12, cancellationToken)).Label = "second-owner";
        }

        var marker = new InvalidOperationException("Failure after canonical node movement was persisted.");
        var callbacks = 0;

        // Act
        var failure = await Record.ExceptionAsync(() => state.Host.SaveGraphHostChangesAsync(
            async callbackCancellationToken =>
            {
                callbacks++;

                var saved = await state.Host.SaveChangesAsync(callbackCancellationToken);

                if (scenario == "callback-failure")
                {
                    throw marker;
                }

                return saved;
            },
            cancellationToken));

        state.Host.ChangeTracker.Clear();
        var oldPresent = await Scope(state.Host)
            .ContainsNodeAsync(1001L, cancellationToken);

        var newPresent = await Scope(state.Host)
            .ContainsNodeAsync(2001L, cancellationToken);

        var source = scenario == "callback-failure"
            ? 1001L
            : 2001L;

        var neighbors = await Scope(state.Host)
            .OutgoingNeighborsOf(source)
            .Select(row => row.Key)
            .ToListAsync(cancellationToken);

        var labels = await state
            .Host
            .Set<Edge>()
            .AsNoTracking()
            .OrderBy(row => row.Id)
            .Select(row => row.Label)
            .ToListAsync(cancellationToken);

        var report = await Scope(state.Host)
            .Maintenance()
            .ValidateAsync(cancellationToken);

        // Assert
        Assert.Equal(1, callbacks);
        Assert.Equal(scenario == "callback-failure", oldPresent);
        Assert.Equal(scenario != "callback-failure", newPresent);
        Assert.Equal(new long[] { 1002, 1003, 1004 }, neighbors.Order());
        Assert.Equal(ExpectedLabels(scenario), labels);
        Assert.True(report.IsValid);
        Assert.Same(transaction, state.Host.Database.CurrentTransaction);
        AssertScenarioFailure(scenario, marker, failure);
    }

    private static string[] ExpectedLabels(
        string scenario
    ) => scenario == "joint-edge"
        ? s_expectedProviderHostNodeTransition1
        : s_expectedProviderHostNodeTransition2;

    private static void AssertScenarioFailure(
        string scenario,
        InvalidOperationException marker,
        Exception? failure
    )
    {
        if (scenario == "callback-failure")
        {
            Assert.Same(marker, failure);
        }
        else
        {
            Assert.Null(failure);
        }
    }

    /// <summary>Native incident identity work grows with node degree rather than all pairs of incident rows.</summary>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task SaveGraphHostChangesAsync_CanonicalNodeIncident_WorkHasNoQuadraticIdentityComparisonRoundtrips(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var small = await ArrangeAsync(target, 12, cancellationToken);
        await using var large = await ArrangeAsync(target, 96, cancellationToken);
        await using var smallTransaction = await small.Host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        await using var largeTransaction = await large.Host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        (await small
            .Host
            .Set<Writer>()
            .SingleAsync(row => row.StorageId == 1, cancellationToken)).CanonicalId = 2001;

        (await large
            .Host
            .Set<Writer>()
            .SingleAsync(row => row.StorageId == 1, cancellationToken)).CanonicalId = 2001;

        var smallBefore = small.Probe.Capture();
        var largeBefore = large.Probe.Capture();

        // Act
        var smallSaved = await small.Host.SaveGraphHostChangesAsync(small.Host.SaveChangesAsync, cancellationToken);
        var smallWork = small
            .Probe
            .Capture()
            .Since(smallBefore);

        var largeSaved = await large.Host.SaveGraphHostChangesAsync(large.Host.SaveChangesAsync, cancellationToken);
        var largeWork = large
            .Probe
            .Capture()
            .Since(largeBefore);

        var smallCount = await Scope(small.Host)
            .OutgoingNeighborsOf(2001L)
            .LongCountAsync(cancellationToken);

        var largeCount = await Scope(large.Host)
            .OutgoingNeighborsOf(2001L)
            .LongCountAsync(cancellationToken);

        // Assert
        Assert.Equal(1, smallSaved);
        Assert.Equal(1, largeSaved);
        Assert.Equal(12L, smallCount);
        Assert.Equal(96L, largeCount);
        Assert.True(smallWork.Starts > 0, "The small save started no native commands.");

        // WHY: Eight times the affected degree permits linear row maintenance and bounded
        // page/metadata overhead. This detects quadratic DB roundtrips without timing a CPU.
        Assert.True(
            largeWork.Starts <= smallWork.Starts * 10,
            $"Native command starts grew from {smallWork.Starts} to {largeWork.Starts} for eight times the degree.");

        Assert.Same(smallTransaction, small.Host.Database.CurrentTransaction);
        Assert.Same(largeTransaction, large.Host.Database.CurrentTransaction);
    }
}
