namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphMutationGroupTests
{
    /// <summary>Quiesces an abandoned native effect reader before completing the outer boundary.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ExecuteAsync_AbandonedEffectReader_ClosesBeforeBoundaryCompletion(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            GraphLocalEdgeMutationTests.Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var setup = database.CreateContext();
        await GraphLocalEdgeMutationTests.SeedAsync(setup, cancellationToken);
        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var writer = host
            .Graph<GraphLocalEdgeMutationTests.LocalGraph>()
            .InGraph(7L)
            .Mutations();

        IAsyncEnumerator<IReadOnlyList<GraphReachabilityChange<long, long>>>? abandoned = null;
        var first = false;

        // Act
        await writer
            .WithReachabilityDelta(
                writer
                    .ReachabilityDelta()
                    .Structural())
            .ExecuteAsync(
                async (children, callbackCancellationToken) =>
                {
                    await children.AddEdgeAsync(1L, 2L, callbackCancellationToken);
                    await children.AddEdgeAsync(2L, 3L, callbackCancellationToken);
                },
                async (effects, callbackCancellationToken) =>
                {
                    abandoned = effects.Reachability!
                        .Added
                        .ReadBatchesAsync(1, callbackCancellationToken)
                        .GetAsyncEnumerator(callbackCancellationToken);

                    first = await abandoned.MoveNextAsync();
                },
                cancellationToken);

        var stored = await host
            .Set<NativeEdge>()
            .CountAsync(cancellationToken);

        var expired = await Record.ExceptionAsync(async () => await abandoned!.MoveNextAsync());
        await abandoned!.DisposeAsync();

        // Assert
        Assert.True(first);
        Assert.Equal(2, stored);
        Assert.Equal(
            GraphErrorCode.LifetimeExpired,
            Assert.IsType<GraphException>(expired)
                .Code);

        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>Borrows the real EF child for unselected business fields and generated journal output.</summary>
    [Theory]
    [MemberData(nameof(BusinessCases))]
    public async Task ExecuteAsync_UnselectedBusiness_SaveInsideConsumeSharesAtomicBoundary(
        string target,
        bool selectedModel,
        bool fail
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            selectedModel
                ? ConfigureBusiness
                : ConfigureOrdinaryBusiness,
            accessRuleFilter: selectedModel,
            hostFilters: false,
            cancellationToken: cancellationToken);

        await using var setup = database.CreateContext();
        if (selectedModel)
        {
            await GraphLocalEdgeMutationTests.SeedProofAsync(setup, advance: true, cancellationToken);
        }
        else
        {
            await GraphLocalEdgeMutationTests.SeedAsync(setup, cancellationToken);
        }

        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var business = await host
            .Set<NativeNode>()
            .SingleAsync(row => row.Id == 3L, cancellationToken);

        var before = business.Payload;
        var writer = selectedModel
            ? host
                .Graph<GraphLocalEdgeMutationTests.LocalProofGraph>()
                .InGraph(7L)
                .Mutations()
            : host
                .Graph<GraphLocalEdgeMutationTests.LocalGraph>()
                .InGraph(7L)
                .Mutations();

        var original = new InvalidOperationException("Injected failure after actual unselected Host persistence.");
        var journal = new GroupBusinessJournal { Message = "business-effect" };
        long generated = 0;
        long direct = -1;

        // Act
        var failure = await Record.ExceptionAsync(() => writer
            .WithDirectChanges()
            .ExecuteAsync(
                async (children, callbackCancellationToken) =>
                    await children.AddEdgeAsync(1L, 2L, callbackCancellationToken),
                async (effects, callbackCancellationToken) =>
                {
                    direct = await effects.DirectEdges!.LongCountAsync(callbackCancellationToken);
                    business.Payload = "host-business";

                    // WHY: The awaited mutation or Host-save operation finishes its callback before this context is
                    // disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    host.Add(journal);

                    // WHY: The awaited mutation or Host-save operation finishes its callback before this context is
                    // disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    await host.SaveGraphHostChangesAsync(

                        // WHY: The awaited Host save runs this save callback before the context is disposed.
                        // ReSharper disable once AccessToDisposedClosure
                        host.SaveChangesAsync,
                        callbackCancellationToken);

                    generated = journal.Id;
                    business.Payload = "host-business-final";

                    // WHY: The awaited mutation or Host-save operation finishes its callback before this context is
                    // disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    await host.SaveGraphHostChangesAsync(

                        // WHY: The awaited Host save runs this save callback before the context is disposed.
                        // ReSharper disable once AccessToDisposedClosure
                        host.SaveChangesAsync,
                        callbackCancellationToken);

                    if (fail)
                    {
                        throw original;
                    }
                },
                cancellationToken));

        var edges = await host
            .Set<NativeEdge>()
            .CountAsync(cancellationToken);

        var journals = await host
            .Set<GroupBusinessJournal>()
            .AsNoTracking()
            .CountAsync(cancellationToken);

        var stored = await host
            .Set<NativeNode>()
            .AsNoTracking()
            .Where(row => row.Id == 3L)
            .Select(row => row.Payload)
            .SingleAsync(cancellationToken);

        // Assert
        Assert.True(generated > 0, failure?.ToString());
        Assert.Equal(generated, journal.Id);
        Assert.Equal(1L, direct);
        Assert.Equal(
            fail
                ? 0
                : 1,
            edges);

        Assert.Equal(
            fail
                ? 0
                : 1,
            journals);

        Assert.Equal(
            fail
                ? before
                : "host-business-final",
            stored);

        Assert.Same(transaction, host.Database.CurrentTransaction);

        if (fail)
        {
            Assert.Same(original, failure);
            Assert.Equal(
                GraphRollbackDisposition.ScopeRolledBackHostUsable,
                GraphFailures.Inspect(original)!.Disposition);
        }
        else
        {
            Assert.Null(failure);
        }
    }

    /// <summary>Accepts genuine EF zero-write saves without manufacturing batch execution or graph changes.</summary>
    [Theory]
    [MemberData(nameof(EmptySaveCases))]
    public async Task ExecuteAsync_EmptyHost_SavesInsideGroupPreserveNoopAndActualTransaction(
        string target,
        bool selectedModel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            selectedModel
                ? ConfigureBusiness
                : ConfigureOrdinaryBusiness,
            accessRuleFilter: selectedModel,
            hostFilters: false,
            cancellationToken: cancellationToken);

        await using var setup = database.CreateContext();

        if (selectedModel)
        {
            await GraphLocalEdgeMutationTests.SeedProofAsync(setup, advance: true, cancellationToken);
        }
        else
        {
            await GraphLocalEdgeMutationTests.SeedAsync(setup, cancellationToken);
        }

        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var writer = selectedModel
            ? host
                .Graph<GraphLocalEdgeMutationTests.LocalProofGraph>()
                .InGraph(7L)
                .Mutations()
            : host
                .Graph<GraphLocalEdgeMutationTests.LocalGraph>()
                .InGraph(7L)
                .Mutations();

        var before = await host
            .Set<NativeNode>()
            .CountAsync(cancellationToken);

        var first = -1;
        var second = -1;
        long direct = -1;

        // Act
        var receipt = await writer
            .WithDirectChanges()
            .ExecuteAsync(
                async (_, callbackCancellationToken) =>
                {
                    first = await host.SaveGraphHostChangesAsync(
                        host.SaveChangesAsync,
                        callbackCancellationToken);

                    second = await host.SaveGraphHostChangesAsync(
                        host.SaveChangesAsync,
                        callbackCancellationToken);
                },
                async (effects, callbackCancellationToken) =>
                    direct = await effects.DirectEdges!.LongCountAsync(callbackCancellationToken),
                cancellationToken);

        var nodes = await host
            .Set<NativeNode>()
            .CountAsync(cancellationToken);

        var edges = await host
            .Set<NativeEdge>()
            .CountAsync(cancellationToken);

        var journals = await host
            .Set<GroupBusinessJournal>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(0, first);
        Assert.Equal(0, second);
        Assert.Equal(0L, direct);
        Assert.Equal(0L, receipt.CompletedOperationCount);
        Assert.False(receipt.HasDirectChanges);
        Assert.Equal(before, nodes);
        Assert.Equal(0, edges);
        Assert.Equal(0, journals);
        Assert.False(host.ChangeTracker.HasChanges());
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }
}
