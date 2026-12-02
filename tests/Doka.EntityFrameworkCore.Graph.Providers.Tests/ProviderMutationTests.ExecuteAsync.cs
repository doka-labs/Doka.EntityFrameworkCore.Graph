namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderMutationTests
{
    /// <summary>
    /// Preserves named idempotence and independent parallel originals for all supported source forms.
    /// </summary>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(NamedSources))]
    public async Task ExecuteAsync_NamedBulk_PreservesIndependentIdentityAndReportsExactNoops(
        string target,
        int source
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var writer = ProviderSeed.Writer(host);
        var query = host
            .Inputs
            .OrderBy(row => row.Id)
            .Select(row => new NamedEdgeInput<long, long>(
                row.EdgeId,
                new EdgeInput<long>(row.Source, row.Target)));

        var rows = await query.ToListAsync(cancellationToken);
        var operation = source switch
        {
            0 => writer.AddNamedEdges(rows),
            1 => writer.AddNamedEdges(Stream(rows, cancellationToken)),
            _ => writer.AddNamedEdgesFrom(query),
        };

        // Act
        var added = await operation.ExecuteAsync(cancellationToken);
        var repeated = await operation.ExecuteAsync(cancellationToken);
        var stored = await host
            .Edges
            .AsNoTracking()
            .OrderBy(row => row.Id)
            .ToListAsync(cancellationToken);

        var report = await ProviderSeed
            .Scope(host)
            .Maintenance()
            .ValidateAsync(cancellationToken);

        // Assert
        Assert.Equal(new GraphAddBatchReceipt(2, 0), added);
        Assert.Equal(new GraphAddBatchReceipt(0, 2), repeated);
        Assert.Equal(new long[] { 101, 102 }, stored.Select(row => row.Id));
        Assert.All(
            stored,
            row =>
            {
                Assert.Equal(5L, row.Source);
                Assert.Equal(6L, row.Target);
            });

        Assert.True(report.IsValid);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>
    /// Captures the initial-to-final relation once so an alternative path prevents false SCIM revocation.
    /// </summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ExecuteAsync_GroupNetDelta_PreservesAlternativeMembershipAndEffectLifetime(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(
            host,
            cancellationToken,
            ProviderSeed.Edge(11, 1, 2),
            ProviderSeed.Edge(12, 2, 4),
            ProviderSeed.Edge(13, 1, 3),
            ProviderSeed.Edge(14, 3, 4));

        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var writer = ProviderSeed.Writer(host);
        var delta = writer
            .ReachabilityDelta()
            .Sources(node => node.Key == 1);

        List<long> lost = [];
        List<long> direct = [];
        GraphEffectSet<GraphReachabilityChange<long, long>>? borrowed = null;

        // Act
        var receipt = await writer
            .WithReachabilityDelta(delta)
            .WithDirectChanges()
            .ExecuteAsync(
                async (group, callbackCancellationToken) =>
                {
                    await group
                        .Edge(12L)
                        .RemoveAsync(callbackCancellationToken);
                },
                async (effects, callbackCancellationToken) =>
                {
                    borrowed = effects.Reachability!.Removed;
                    lost = await borrowed
                        .Select(pair => pair.Target.Key)
                        .ToListAsync(callbackCancellationToken);

                    direct = await effects.DirectEdges!
                        .Select(change => change.Edge.Key)
                        .ToListAsync(callbackCancellationToken);
                },
                cancellationToken);

        var expired = await Record.ExceptionAsync(() => borrowed!.LongCountAsync(cancellationToken));
        var reached = await ProviderSeed
            .Scope(host)
            .ReachableFrom(1)
            .ToListAsync(cancellationToken);

        var valid = await ProviderSeed
            .Scope(host)
            .Maintenance()
            .ValidateAsync(cancellationToken);

        // Assert
        Assert.True(receipt.HasDirectChanges);
        Assert.Equal(1L, receipt.CompletedOperationCount);
        Assert.Empty(lost);
        Assert.Equal(12L, Assert.Single(direct));
        Assert.Equal(
            new long[] { 2, 3, 4 },
            reached
                .Select(node => node.Key)
                .Order());

        Assert.Equal(
            GraphErrorCode.LifetimeExpired,
            Assert.IsType<GraphException>(expired)
                .Code);

        Assert.True(valid.IsValid);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>Rolls back all earlier children after a business rejection while preserving outer Host work.</summary>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(
        nameof(ProviderSuppliedIdentityTests.SuppliedKeyTargets),
        MemberType = typeof(ProviderSuppliedIdentityTests))]
    public async Task ExecuteAsync_FailedGroup_CompensatesEveryChildWithoutCommittingOrAbortingTheHost(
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

        await host
            .Inputs
            .Where(row => row.Id == 1)
            .ExecuteUpdateAsync(
                update => update
                    .SetProperty(row => row.Correlation, "outer-prefix"),
                cancellationToken);

        var writer = ProviderSeed.Writer(host);

        // Act
        var failure = await Record.ExceptionAsync(() => writer.ExecuteAsync(
            async (group, callbackCancellationToken) =>
            {
                await group.AddNamedEdgeAsync(101L, new EdgeInput<long>(2, 4), callbackCancellationToken);
                await group.AddNamedEdgeAsync(102L, new EdgeInput<long>(4, 999), callbackCancellationToken);
            },
            cancellationToken));

        var stored = await host
            .Edges
            .AsNoTracking()
            .OrderBy(row => row.Id)
            .ToListAsync(cancellationToken);

        var prefix = await host
            .Inputs
            .Where(row => row.Id == 1)
            .Select(row => row.Correlation)
            .SingleAsync(cancellationToken);

        var valid = await ProviderSeed
            .Scope(host)
            .Maintenance()
            .ValidateAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphReferenceRole.Node,
            Assert.IsType<GraphReferenceException>(failure)
                .Role);

        Assert.Equal(
            11L,
            Assert.Single(stored)
                .Id);

        Assert.Equal("outer-prefix", prefix);
        Assert.True(valid.IsValid);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    /// <summary>Completes finite input capture before any destination effect when the source later fails.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ExecuteAsync_FailingInputSource_PreservesItsExceptionAndLeavesNoPartialDestination(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var original = new InvalidOperationException("Fixture input failed after its first item.");
        var operation = ProviderSeed
            .Writer(host)
            .AddNamedEdges(FailingSource(original, cancellationToken));

        // Act
        var failure = await Record.ExceptionAsync(() => operation.ExecuteAsync(cancellationToken));
        var stored = await host
            .Edges
            .AsNoTracking()
            .CountAsync(cancellationToken);

        var recovered = await ProviderSeed
            .Scope(host)
            .Nodes
            .LongCountAsync(cancellationToken);

        // Assert
        Assert.Same(original, failure);
        Assert.Equal(0, stored);
        Assert.Equal(6L, recovered);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    /// <summary>Captures an overlapping native input relation before inserting generated destination rows.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ExecuteAsync_DatabaseProjectionInput_IsFiniteEvenWhenItReadsTheDestinationTable(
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

        var operation = ProviderSeed
            .Writer(host)
            .CreateEdgesFrom(
                host
                    .Edges
                    .AsNoTracking()
                    .Select(row => new EdgeInput<long>(row.Source, row.Target)));

        // Act
        var receipt = await operation.ExecuteAsync(cancellationToken);
        var stored = await host
            .Edges
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(new GraphCreateBatchReceipt(1), receipt);
        Assert.Equal(2, stored.Count);
        Assert.Equal(
            2,
            stored
                .Select(row => row.Id)
                .Distinct()
                .Count());

        Assert.All(
            stored,
            row =>
            {
                Assert.Equal(1L, row.Source);
                Assert.Equal(2L, row.Target);
            });

        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
    }
}
