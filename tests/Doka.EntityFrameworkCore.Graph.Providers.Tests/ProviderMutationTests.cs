namespace Doka.Graph.Providers.Tests;

/// <summary>
/// Checks direct mutations, bulk sources, generated references and atomic groups through public APIs.
/// </summary>
public sealed class ProviderMutationTests
{
    private readonly ProviderDatabaseFixture _fixture;

    public ProviderMutationTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Gets complete, finite asynchronous and native EF projection input variants for each target.</summary>
    public static TheoryData<string, int> Sources
    {
        get
        {
            var data = new TheoryData<string, int>();

            var targets = ProviderTarget.Selected();

            // WHY: Keep the selected IReadOnlyList indexed while expanding its targets into theory cases in selection
            // order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                var target = targets[index];

                for (var source = 0; source < 3; source++)
                {
                    data.Add(target.Alias, source);
                }
            }

            return data;
        }
    }

    /// <summary>
    /// Preserves named idempotence and independent parallel originals for all supported source forms.
    /// </summary>
    [Theory]
    [MemberData(nameof(Sources))]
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
    /// Associates each generated reference with its actual input correlation instead of row ordering.
    /// </summary>
    [Theory]
    [MemberData(nameof(Sources))]
    public async Task ExecuteWithReferencesAsync_GeneratedBulk_RetainsExactCorrelationsAndCallbackLifetime(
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
            .OrderByDescending(row => row.Id)
            .Select(row =>
                new CorrelatedEdgeInput<EdgeInput<long>, string>(
                    row.Correlation,
                    new EdgeInput<long>(
                        1L,
                        row.Id == 1
                            ? 2L
                            : 3L)));

        var rows = await query.ToListAsync(cancellationToken);
        var operation = source switch
        {
            0 => writer.CreateCorrelatedEdges(rows),
            1 => writer.CreateCorrelatedEdges(Stream(rows, cancellationToken)),
            _ => writer.CreateCorrelatedEdgesFrom(query),
        };

        GraphEffectSet<GraphCreatedEdge<long, long, long, string>>? borrowed = null;
        List<CreatedProjection> owned = [];

        // Act
        var receipt = await operation.ExecuteWithReferencesAsync(
            async (references, callbackCancellationToken) =>
            {
                borrowed = references;
                owned = await references
                    .Select(row => new CreatedProjection(row.Correlation, row.Edge.Key))
                    .ToListAsync(callbackCancellationToken);
            },
            cancellationToken);

        var expired = await Record.ExceptionAsync(() => borrowed!.LongCountAsync(cancellationToken));
        var stored = await host
            .Edges
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(new GraphCreateBatchReceipt(2), receipt);
        Assert.Equal(2, owned.Count);
        Assert.Equal(
            2,
            owned
                .Select(row => row.Key)
                .Distinct()
                .Count());

        Assert.All(
            owned,
            row => Assert.Equal(
                row.Correlation == "first"
                    ? 2L
                    : 3L,
                stored.Single(edge => edge.Id == row.Key)
                    .Target));

        Assert.Equal(
            GraphErrorCode.LifetimeExpired,
            Assert.IsType<GraphException>(expired)
                .Code);

        Assert.Empty(host.ChangeTracker.Entries());
    }

    /// <summary>Changes selected typed fields without implicit Host saves or tracker synchronization.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task UpdateAsync_TypedDataMutations_PreserveOriginalStructureAndNoopVersions(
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

        var writer = ProviderSeed.Writer(host);
        var created = await writer
            .WithData(ProviderGraph.EdgeData)
            .CreateEdgeAsync(new EdgeInput<long>(1, 2), new ProviderEdgeData("before"), cancellationToken);

        var data = writer
            .Edge(created)
            .WithData(ProviderGraph.EdgeData);

        // Act
        var changed = await data.UpdateAsync(change => change.Set(value => value.Label, "after"), cancellationToken);
        var version = await writer
            .Edge(created)
            .ReadVersionAsync(cancellationToken);

        var unchanged = await data.ReplaceAsync(new ProviderEdgeData("after"), cancellationToken);
        var same = await writer
            .Edge(created)
            .ReadVersionAsync(cancellationToken);

        var stored = await host
            .Edges
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphChangeOutcome.Changed, changed.Outcome);
        Assert.Equal(GraphChangeOutcome.Unchanged, unchanged.Outcome);
        Assert.Equal(version.Export(), same.Export());
        Assert.Equal(created.Key, stored.Id);
        Assert.Equal("after", stored.Label);
        Assert.Equal(1L, stored.Source);
        Assert.Equal(2L, stored.Target);
        Assert.Empty(host.ChangeTracker.Entries());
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
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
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

    /// <summary>
    /// Rejects restricted node removal, then detaches incident originals and clears remaining relationships.
    /// </summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task RemoveAsync_NodeAndInstanceLifecycles_PreserveTheirDistinctExplicitMeanings(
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
            ProviderSeed.Edge(13, 3, 4));

        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var writer = ProviderSeed.Writer(host);

        // Act
        var restricted = await Record.ExceptionAsync(() => writer
            .Node(2)
            .RemoveAsync(cancellationToken));

        var detached = await writer
            .Node(2)
            .DetachAsync(cancellationToken);

        var retained = await host
            .Edges
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var cleared = await writer.Instance.ClearEdgesAsync(cancellationToken);
        var nodes = await ProviderSeed
            .Scope(host)
            .Nodes
            .LongCountAsync(cancellationToken);

        var edges = await ProviderSeed
            .Scope(host)
            .Edges
            .LongCountAsync(cancellationToken);

        var valid = await ProviderSeed
            .Scope(host)
            .Maintenance()
            .ValidateAsync(cancellationToken);

        // Assert
        Assert.IsType<GraphMutationRejectedException>(restricted);
        Assert.Equal(GraphRemoveOutcome.Removed, detached.Outcome);
        Assert.Equal(
            13L,
            Assert.Single(retained)
                .Id);

        Assert.Equal(new GraphRemoveBatchReceipt(1), cleared);
        Assert.Equal(5L, nodes);
        Assert.Equal(0L, edges);
        Assert.True(valid.IsValid);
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

    /// <summary>Rejects cancellation before publishing an asynchronous source's first item.</summary>
    [Fact]
    public async Task MoveNextAsync_AsyncInput_RejectsCancellationBeforeFirstDemand()
    {
        // Arrange
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        int[] values = [1, 2];
        await cancellation.CancelAsync();
        await using var cursor = Stream(values, cancellation.Token)
            .GetAsyncEnumerator(cancellation.Token);

        // Act
        var failure = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cursor
            .MoveNextAsync()
            .AsTask());

        // Assert
        Assert.Equal(cancellation.Token, failure.CancellationToken);
    }

    /// <summary>Observes cancellation between source demands without publishing another item.</summary>
    [Fact]
    public async Task CancelAsync_AsyncInput_RejectsCancellationBetweenDemands()
    {
        // Arrange
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        int[] values = [1, 2];
        await using var cursor = Stream(values, cancellation.Token)
            .GetAsyncEnumerator(cancellation.Token);

        var first = await cursor.MoveNextAsync();

        // Act
        await cancellation.CancelAsync();
        var failure = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cursor
            .MoveNextAsync()
            .AsTask());

        // Assert
        Assert.True(first);
        Assert.Equal(cancellation.Token, failure.CancellationToken);
    }

    private static async IAsyncEnumerable<NamedEdgeInput<long, long>> FailingSource(
        Exception original,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        yield return new NamedEdgeInput<long, long>(101, new EdgeInput<long>(1, 2));
        await Task.Yield();
        cancellationToken.ThrowIfCancellationRequested();

        throw original;
    }

    private static async IAsyncEnumerable<T> Stream<T>(
        IReadOnlyList<T> values,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        // WHY: Read the indexed input in order while preserving each pending yield and cancellation check.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < values.Count; index++)
        {
            // WHY: A genuinely pending MoveNextAsync exercises asynchronous source ownership.
            await Task.Yield();
            cancellationToken.ThrowIfCancellationRequested();

            yield return values[index];
        }
    }

    private sealed record CreatedProjection(
        string Correlation,
        long Key
    );
}
