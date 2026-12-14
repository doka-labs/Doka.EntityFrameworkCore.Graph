namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderHostMaintenanceTests
{
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task RemoveUsingHostAsync_CoordinatedRuleRemoval_DeletesEdgeAndDerivedRows(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(host, cancellationToken, ProviderSeed.Edge(11, 1, 2));
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var rule = await AddHostRuleAsync(host, cancellationToken);
        var edge = ProviderSeed
            .Writer(host)
            .Edge(11);

        // Act
        var receipt = await edge.RemoveUsingHostAsync(
            async callbackCancellationToken =>
            {
                host.UtcRules.Remove(rule);
                await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, callbackCancellationToken);
            },
            cancellationToken);

        // Assert
        Assert.Equal(GraphRemoveOutcome.Removed, receipt.Outcome);
        Assert.False(await host.UtcRules.AnyAsync(cancellationToken));
        Assert.False(await host.Edges.AnyAsync(cancellationToken));
        Assert.False(await host.EdgeWindows.AnyAsync(cancellationToken));
        Assert.False(await host.Sections.AnyAsync(cancellationToken));
    }

    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task RemoveUsingHostAsync_HostKeepsRule_RejectsAndRestoresOwnedFeatures(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(host, cancellationToken, ProviderSeed.Edge(11, 1, 2));
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        await AddHostRuleAsync(host, cancellationToken);
        var edge = ProviderSeed
            .Writer(host)
            .Edge(11);

        // Act
        var error = await Record.ExceptionAsync(() => edge.RemoveUsingHostAsync(
            static _ => Task.CompletedTask,
            cancellationToken));

        // Assert
        var rejected = Assert.IsType<GraphMutationRejectedException>(error);
        Assert.Equal(GraphMutationRejectionReason.HostLifecycleRequired, rejected.Reason);
        Assert.True(await host.UtcRules.AnyAsync(cancellationToken));
        Assert.True(await host.Edges.AnyAsync(cancellationToken));
        Assert.True(await host.EdgeWindows.AnyAsync(cancellationToken));
        Assert.True(await host.Sections.AnyAsync(cancellationToken));
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task RemoveUsingHostAsync_CallbackCancelsAfterDelete_RestoresOriginalRule(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(host, cancellationToken, ProviderSeed.Edge(11, 1, 2));
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        await AddHostRuleAsync(host, cancellationToken);
        var edge = ProviderSeed
            .Writer(host)
            .Edge(11);

        using var source = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => edge.RemoveUsingHostAsync(
            async callbackCancellationToken =>
            {
                // WHY: Removal awaits the entire callback inside the host lifetime.
                // ReSharper disable once AccessToDisposedClosure
                await host
                    .UtcRules
                    .Where(rule => rule.EdgeId == 11)
                    .ExecuteDeleteAsync(callbackCancellationToken);

                // WHY: The linked source outlives the awaited removal callback.
                // ReSharper disable once AccessToDisposedClosure
                await source.CancelAsync();
            },
            source.Token));

        // Assert
        Assert.IsAssignableFrom<OperationCanceledException>(error);
        Assert.True(await host.UtcRules.AnyAsync(cancellationToken));
        Assert.True(await host.Edges.AnyAsync(cancellationToken));
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task RemoveUsingHostAsync_HostDeletesEdge_RejectsAndRestoresOriginal(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(host, cancellationToken, ProviderSeed.Edge(11, 1, 2));
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var edge = ProviderSeed
            .Writer(host)
            .Edge(11);

        host.EdgeWindows.RemoveRange(await host.EdgeWindows.ToListAsync(cancellationToken));
        host.Sections.RemoveRange(await host.Sections.ToListAsync(cancellationToken));
        host.Edges.Remove(await host.Edges.SingleAsync(cancellationToken));

        // Act
        var error = await Record.ExceptionAsync(() => edge.RemoveUsingHostAsync(

            // WHY: The awaited removal owns the callback through completion.
            // ReSharper disable once AccessToDisposedClosure
            callbackCancellationToken => host.SaveGraphHostChangesAsync(

                // WHY: The host remains alive through the awaited save.
                // ReSharper disable once AccessToDisposedClosure
                host.SaveChangesAsync,
                callbackCancellationToken),
            cancellationToken));

        // Assert
        var rejected = Assert.IsType<GraphMutationRejectedException>(error);
        Assert.Equal(GraphMutationRejectionReason.StateInvariantViolation, rejected.Reason);
        Assert.True(await host.Edges.AnyAsync(cancellationToken));
        Assert.True(await host.EdgeWindows.AnyAsync(cancellationToken));
        Assert.True(await host.Sections.AnyAsync(cancellationToken));
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    private static async Task<ProviderUtcRule> AddHostRuleAsync(
        ProviderContext host,
        CancellationToken cancellationToken
    )
    {
        var rule = new ProviderUtcRule
        {
            Id = 31,
            EdgeId = 11,
            StartUtc = ProviderSeed.Epoch,
            EndUtc = ProviderSeed.Epoch.AddHours(1),
            Period = TimeSpan.FromDays(1),
            Count = 2,
        };

        host.UtcRules.Add(rule);
        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);

        return rule;
    }
}
