namespace Doka.Graph.Consumer.Tests;

public sealed partial class PublicMutationContractTests
{
    /// <summary>Reports named idempotence with typed data across all actual input contracts.</summary>
    [Theory]
    [MemberData(nameof(Sources))]
    public async Task ExecuteAsync_TypedNamedBulk_PreservesParallelIdentityAndReportsActualNoops(
        string target,
        int source
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeScim: false);
        await using var host =
            database.CreateContext<PublicContractContext>(options => new PublicContractContext(options));

        await SeedAsync(host, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var writer = Writer(host)
            .WithData(PublicContractContext.EdgeData);

        var query = host
            .Inputs
            .OrderBy(row => row.Id)
            .Select(row =>
                new GraphDataInput<NamedEdgeInput<long, Guid>, ContractData>(
                    new NamedEdgeInput<long, Guid>(row.Key, new EdgeInput<long>(row.Source, row.Target)),
                    GraphValue.Specified(new ContractData(row.Label, row.Weight))));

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
            .OrderBy(row => row.Weight)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(new GraphAddBatchReceipt(2, 0), added);
        Assert.Equal(new GraphAddBatchReceipt(0, 2), repeated);
        Assert.Equal(
            rows
                .Select(row => row.Input.Key)
                .Order(),
            stored
                .Select(row => row.Key)
                .Order());

        Assert.Equal(["first", "second"], stored.Select(row => row.Label));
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

    /// <summary>Reports plain named bulk counts for every source without requiring creation data.</summary>
    [Theory]
    [MemberData(nameof(Sources))]
    public async Task ExecuteAsync_NamedBulkWithoutData_KeepsDestinationDefaults(
        string target,
        int source
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeScim: false);
        await using var host =
            database.CreateContext<PublicContractContext>(options => new PublicContractContext(options));

        await SeedAsync(host, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var writer = Writer(host);
        var query = host
            .Inputs
            .OrderBy(row => row.Id)
            .Select(row =>
                new NamedEdgeInput<long, Guid>(row.Key, new EdgeInput<long>(row.Source, row.Target)));

        var rows = await query.ToListAsync(cancellationToken);
        var operation = source switch
        {
            0 => writer.AddNamedEdges(rows),
            1 => writer.AddNamedEdges(Stream(rows, cancellationToken)),
            _ => writer.AddNamedEdgesFrom(query),
        };

        // Act
        var receipt = await operation.ExecuteAsync(cancellationToken);
        var stored = await host
            .Edges
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(new GraphAddBatchReceipt(2, 0), receipt);
        Assert.Equal(2, stored.Count);
        Assert.All(
            stored,
            row =>
            {
                Assert.Equal("default", row.Label);
                Assert.Equal(0, row.Weight);
            });
    }

    /// <summary>Creates distinct generated originals for repeated endpoint pairs under all input variants.</summary>
    [Theory]
    [MemberData(nameof(Sources))]
    public async Task ExecuteAsync_GeneratedBulkWithoutData_CreatesIndependentOriginals(
        string target,
        int source
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeScim: false);
        await using var host =
            database.CreateContext<PublicContractContext>(options => new PublicContractContext(options));

        await SeedAsync(host, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var writer = Writer(host);
        var query = host
            .Inputs
            .OrderBy(row => row.Id)
            .Select(row => new EdgeInput<long>(row.Source, row.Target));

        var rows = await query.ToListAsync(cancellationToken);
        var operation = source switch
        {
            0 => writer.CreateEdges(rows),
            1 => writer.CreateEdges(Stream(rows, cancellationToken)),
            _ => writer.CreateEdgesFrom(query),
        };

        // Act
        var receipt = await operation.ExecuteAsync(cancellationToken);
        var stored = await host
            .Edges
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(new GraphCreateBatchReceipt(2), receipt);
        Assert.Equal(
            2,
            stored
                .Select(row => row.Key)
                .Distinct()
                .Count());

        Assert.All(
            stored,
            row =>
            {
                Assert.NotEqual(Guid.Empty, row.Key);
                Assert.Equal("default", row.Label);
            });
    }

    /// <summary>Creates typed generated originals without opting into returned correlation relations.</summary>
    [Theory]
    [MemberData(nameof(Sources))]
    public async Task ExecuteAsync_TypedGeneratedBulk_PreservesExplicitValues(
        string target,
        int source
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeScim: false);
        await using var host =
            database.CreateContext<PublicContractContext>(options => new PublicContractContext(options));

        await SeedAsync(host, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var writer = Writer(host)
            .WithData(PublicContractContext.EdgeData);

        var query = host
            .Inputs
            .OrderBy(row => row.Id)
            .Select(row =>
                new GraphDataInput<EdgeInput<long>, ContractData>(
                    new EdgeInput<long>(row.Source, row.Target),
                    GraphValue.Specified(new ContractData(row.Label, row.Weight))));

        var rows = await query.ToListAsync(cancellationToken);
        var operation = source switch
        {
            0 => writer.CreateEdges(rows),
            1 => writer.CreateEdges(Stream(rows, cancellationToken)),
            _ => writer.CreateEdgesFrom(query),
        };

        // Act
        var receipt = await operation.ExecuteAsync(cancellationToken);
        var stored = await host
            .Edges
            .AsNoTracking()
            .OrderBy(row => row.Weight)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(new GraphCreateBatchReceipt(2), receipt);
        Assert.Equal(["first", "second"], stored.Select(row => row.Label));
        Assert.Equal([11, 22], stored.Select(row => row.Weight));
        Assert.Equal(
            2,
            stored
                .Select(row => row.Key)
                .Distinct()
                .Count());
    }

    /// <summary>A failure after a successful child removes every provisional group write.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task ExecuteAsync_AtomicGroupFailure_RestoresEdgesAndRemainsInsideHostTransaction(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeScim: false);
        await using var host =
            database.CreateContext<PublicContractContext>(options => new PublicContractContext(options));

        await SeedAsync(host, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var writer = Writer(host);
        var key = Guid.NewGuid();
        await writer.AddNamedEdgeAsync(key, new EdgeInput<long>(1, 2), cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => writer.ExecuteAsync(
            async (group, callbackCancellationToken) =>
            {
                await group
                    .WithData(PublicContractContext.EdgeData)
                    .CreateEdgeAsync(
                        new EdgeInput<long>(2, 3),
                        new ContractData("provisional", 77),
                        callbackCancellationToken);

                await group.AddNamedEdgeAsync(key, new EdgeInput<long>(3, 1), callbackCancellationToken);
            },
            cancellationToken));

        var stored = await host
            .Edges
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        // Assert
        Assert.IsType<GraphMutationRejectedException>(failure);
        Assert.Equal(
            key,
            Assert.Single(stored)
                .Key);

        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    /// <summary>A completed group publishes native direct effects but leaves commit ownership with its Host.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task ExecuteAsync_AtomicSuccessEffects_AreOwnedCopiesAndHostRollbackRemovesAllWrites(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeScim: false);
        await using var host =
            database.CreateContext<PublicContractContext>(options => new PublicContractContext(options));

        await SeedAsync(host, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var writer = Writer(host);
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        List<Guid> owned = [];
        long count = -1;

        // Act
        var receipt = await writer
            .WithDirectChanges()
            .ExecuteAsync(
                async (group, callbackCancellationToken) =>
                {
                    await group.AddNamedEdgeAsync(first, new EdgeInput<long>(1, 2), callbackCancellationToken);
                    await group.AddNamedEdgeAsync(second, new EdgeInput<long>(2, 3), callbackCancellationToken);
                },
                async (effects, callbackCancellationToken) =>
                {
                    count = await effects.DirectEdges!
                        .Where(change => change.Kind == GraphDirectEdgeChangeKind.Added)
                        .LongCountAsync(callbackCancellationToken);

                    owned = await effects.DirectEdges!
                        .Select(change => change.Edge.Key)
                        .ToListAsync(callbackCancellationToken);
                },
                cancellationToken);

        await transaction.RollbackAsync(cancellationToken);
        await using var observer =
            database.CreateContext<PublicContractContext>(options => new PublicContractContext(options));

        var stored = await observer
            .Edges
            .AsNoTracking()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(2L, receipt.CompletedOperationCount);
        Assert.True(receipt.HasDirectChanges);
        Assert.Equal(2L, count);
        Assert.Equal(new[] { first, second }.Order(), owned.Order());
        Assert.Equal(0, stored);
    }

    /// <summary>An invalid final input rolls back every provisional creation from the same finite source.</summary>
    [Theory]
    [MemberData(nameof(Sources))]
    public async Task ExecuteAsync_BulkInvalidFinalInput_RestoresTheCompleteAttempt(
        string target,
        int source
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeScim: false);
        await using var host =
            database.CreateContext<PublicContractContext>(options => new PublicContractContext(options));

        await SeedAsync(host, cancellationToken);
        await host
            .Inputs
            .Where(row => row.Id == 2)
            .ExecuteUpdateAsync(
                changes => changes.SetProperty(row => row.Target, 999L),
                cancellationToken);

        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var writer = Writer(host);
        var query = host
            .Inputs
            .OrderBy(row => row.Id)
            .Select(row => new EdgeInput<long>(row.Source, row.Target));

        var rows = await query.ToListAsync(cancellationToken);
        var operation = source switch
        {
            0 => writer.CreateEdges(rows),
            1 => writer.CreateEdges(Stream(rows, cancellationToken)),
            _ => writer.CreateEdgesFrom(query),
        };

        // Act
        var failure = await Record.ExceptionAsync(() => operation.ExecuteAsync(cancellationToken));
        var stored = await host
            .Edges
            .AsNoTracking()
            .CountAsync(cancellationToken);

        var nodes = await host
            .Nodes
            .AsNoTracking()
            .Select(node => node.Id)
            .ToListAsync(cancellationToken);

        // Assert
        var missing = Assert.IsType<GraphReferenceException>(failure);
        Assert.Equal(GraphReferenceRole.Node, missing.Role);
        Assert.Equal(GraphErrorCode.RequiredReferenceMissing, missing.Code);
        Assert.Equal(999L, rows[^1].Target);
        Assert.DoesNotContain(rows[^1].Target, nodes);
        Assert.Contains(rows[0].Target, nodes);
        Assert.All(rows, row => Assert.Contains(row.Source, nodes));
        Assert.Equal(0, stored);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }
}
