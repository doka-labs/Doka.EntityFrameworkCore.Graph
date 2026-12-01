namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderHostIncrementalTests
{
    /// <summary>Different existing owners keep their original images across successive saves in one group.</summary>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ExecuteAsync_MultipleHost_SavesRestoreDistinctExistingRowsAfterLaterGroupFailure(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var state = await ArrangeAsync(target, "node-data", 8, cancellationToken);
        var marker = new InvalidOperationException("Failure after the second distinct Host owner was saved.");
        var callbacks = 0;

        // Act
        var failure = await Record.ExceptionAsync(() => Scope(state.Host)
            .Mutations()
            .ExecuteAsync(
                async (_, callbackCancellationToken) =>
                {
                    // WHY: The awaited mutation group joins this callback and any nested save before disposing the
                    // captured Host.
                    // ReSharper disable once AccessToDisposedClosure
                    await state.Host.SaveGraphHostChangesAsync(
                        async currentCancellationToken =>
                        {
                            callbacks++;

                            // WHY: The awaited mutation group joins this callback and any nested save before disposing
                            // the captured Host.
                            // ReSharper disable once AccessToDisposedClosure
                            return await state.Host.SaveChangesAsync(currentCancellationToken);
                        },
                        callbackCancellationToken);

                    // WHY: The awaited mutation group joins this callback and any nested save before disposing the
                    // captured Host.
                    // ReSharper disable once AccessToDisposedClosure
                    var second = await state
                        .Host
                        .Set<Node>()
                        .SingleAsync(row => row.Id == 2, callbackCancellationToken);

                    second.Label = "second-owner";

                    // WHY: The awaited mutation group joins this callback and any nested save before disposing the
                    // captured Host.
                    // ReSharper disable once AccessToDisposedClosure
                    await state.Host.SaveGraphHostChangesAsync(
                        async currentCancellationToken =>
                        {
                            callbacks++;

                            // WHY: The awaited mutation group joins this callback and any nested save before disposing
                            // the captured Host.
                            // ReSharper disable once AccessToDisposedClosure
                            return await state.Host.SaveChangesAsync(currentCancellationToken);
                        },
                        callbackCancellationToken);

                    throw marker;
                },
                cancellationToken));

        state.Host.ChangeTracker.Clear();
        var labels = await state
            .Host
            .Set<Node>()
            .AsNoTracking()
            .Where(row => row.Id <= 2)
            .OrderBy(row => row.Id)
            .Select(row => row.Label)
            .ToListAsync(cancellationToken);

        var report = await Scope(state.Host)
            .Maintenance()
            .ValidateAsync(cancellationToken);

        // Assert
        Assert.Same(marker, failure);
        Assert.Equal(2, callbacks);
        Assert.Equal(s_expectedProviderHostIncremental1, labels);
        Assert.True(report.IsValid);
        Assert.Same(state.Transaction, state.Host.Database.CurrentTransaction);
    }
}
