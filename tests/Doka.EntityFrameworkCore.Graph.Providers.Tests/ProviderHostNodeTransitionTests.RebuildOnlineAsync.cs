namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderHostNodeTransitionTests
{
    /// <summary>Capturing generations receive the same canonical-node transition as the active generation.</summary>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task RebuildOnlineAsync_CanonicalNode_MoveDuringOnlineCapturePublishesBothCompactGenerations(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var state = await ArrangeAsync(target, 3, cancellationToken);
        var moved = false;

        // Act
        var receipt = await Scope(state.Host)
            .Maintenance()
            .RebuildOnlineAsync(
                async (phase, callbackCancellationToken) =>
                {
                    await using (var host = Context(state.Database))
                    await using (var transaction = await host.Database.BeginTransactionAsync(
                        phase.RequiredIsolation,
                        callbackCancellationToken))
                    {
                        await phase.ExecuteAsync(Scope(host), callbackCancellationToken);
                        await transaction.CommitAsync(callbackCancellationToken);
                    }

                    if (phase.Kind is GraphRebuildPhaseKind.PrepareCapture)
                    {
                        await using var host = Context(state.Database);
                        await using var transaction = await host.Database.BeginTransactionAsync(
                            ProviderTarget.MutationIsolation,
                            callbackCancellationToken);

                        (await host
                            .Set<Writer>()
                            .SingleAsync(row => row.StorageId == 1, callbackCancellationToken)).CanonicalId = 2001;

                        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, callbackCancellationToken);
                        await transaction.CommitAsync(callbackCancellationToken);
                        moved = true;
                    }
                },
                cancellationToken);

        // WHY: Maintenance validation uses the protected maintenance boundary even though
        // it does not alter authoritative data; ordinary query isolation is weaker on PostgreSQL.
        await using var inspection = await state.Host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var report = await Scope(state.Host)
            .Maintenance()
            .ValidateAsync(cancellationToken);

        var oldPresent = await Scope(state.Host)
            .ContainsNodeAsync(1001L, cancellationToken);

        var neighbors = await Scope(state.Host)
            .OutgoingNeighborsOf(2001L)
            .Select(row => row.Key)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.True(moved);
        Assert.Equal(GraphRebuildMode.Online, receipt.Mode);
        Assert.True(report.IsValid);
        Assert.False(oldPresent);
        Assert.Equal(new long[] { 1002, 1003, 1004 }, neighbors.Order());
    }
}
