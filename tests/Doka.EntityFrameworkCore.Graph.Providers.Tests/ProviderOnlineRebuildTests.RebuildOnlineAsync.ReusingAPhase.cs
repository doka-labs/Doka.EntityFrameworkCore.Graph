namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderOnlineRebuildTests
{
    /// <summary>Reusing a single phase poisons its outer result even when the second error is caught.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task RebuildOnlineAsync_ReusingAPhase_CannotBeHiddenByTheRunner(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var caller = Context(database);
        Exception? caught = null;

        // Act
        var failure = await Record.ExceptionAsync(() => Scope(caller)
            .Maintenance()
            .RebuildOnlineAsync(
                async (phase, callbackCancellationToken) =>
                {
                    // WHY: RebuildOnlineAsync joins its phase callbacks, including recovery, before this outer resource
                    // is disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    await using var host = Context(database);
                    await using var transaction = await host.Database.BeginTransactionAsync(
                        phase.RequiredIsolation,
                        callbackCancellationToken);

                    await phase.ExecuteAsync(Scope(host), callbackCancellationToken);
                    caught = await Record.ExceptionAsync(() =>
                        phase.ExecuteAsync(Scope(host), callbackCancellationToken));

                    await transaction.RollbackAsync(callbackCancellationToken);
                },
                cancellationToken));

        // Assert
        Assert.IsType<InvalidOperationException>(caught);
        Assert.Same(caught, failure);
        Assert.Equal(
            GraphRebuildPhaseKind.PrepareCapture,
            GraphFailures.Inspect(failure!)
                ?.OnlineRebuild?.FailedPhase);
    }

    /// <summary>A compatible phase Host cannot have its stricter mandatory limit bypassed by the caller.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task RebuildOnlineAsync_PhaseHostHardCaps_RemainEffectiveInsideTheSharedRebuildBudget(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var caller = Context(database);

        // Act
        var failure = await Record.ExceptionAsync(() => Scope(caller)
            .Maintenance()
            .RebuildOnlineAsync(
                async (phase, callbackCancellationToken) =>
                {
                    // WHY: RebuildOnlineAsync joins its phase callbacks, including recovery, before this outer resource
                    // is disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    await using var host = database.CreateContext<OnlineContext>(
                        options => new OnlineContext(
                            new DbContextOptionsBuilder<OnlineContext>(options).EnableServiceProviderCaching(false)
                                .Options),
                        graphOptions: graph => graph.QueryLimits(
                            new GraphQueryOptions
                            {
                                MaxRetainedSearchStates = 0,
                            }));

                    await using var transaction = await host.Database.BeginTransactionAsync(
                        phase.RequiredIsolation,
                        callbackCancellationToken);

                    await phase.ExecuteAsync(Scope(host), callbackCancellationToken);
                    await transaction.CommitAsync(callbackCancellationToken);
                },
                cancellationToken));

        var status = await Scope(caller)
            .Maintenance()
            .InspectOnlineRebuildAsync(cancellationToken);

        // Assert
        Assert.IsType<GraphBudgetExceededException>(failure);
        Assert.Equal(GraphRecoveryRequirement.NotRequired, status.Recovery);
    }
}
