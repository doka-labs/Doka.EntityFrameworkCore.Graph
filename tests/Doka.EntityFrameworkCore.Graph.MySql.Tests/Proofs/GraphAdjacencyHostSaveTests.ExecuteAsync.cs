namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphAdjacencyHostSaveTests
{
    /// <summary>Preserves genuine EF preparation failure and releases the coordinator for a later save.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task ExecuteAsync_HostKeyPreparationFailure_PreservesPrimaryCleanupAndCoordinatorReuse(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken, original: true);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var original = await context
            .Set<NativeEdge>()
            .SingleAsync(cancellationToken);

        original.GraphId = 8;
        var execution =
            new GraphExecutionScope(new GraphQueryOptions { MaxRetainedSearchStates = 4096 }, cancellationToken);

        var coordinator = context.GetService<GraphHostSaveCoordinator>();
        var commands = database.Probe.Commands.Count;
        var calls = 0;

        // Act
        var failure = await Record.ExceptionAsync(() => coordinator.ExecuteAsync(
            context,
            execution,
            saveCancellationToken =>
            {
                calls++;

                // WHY: The awaited mutation or Host-save operation finishes its callback before this context is
                // disposed.
                // ReSharper disable once AccessToDisposedClosure
                return context.SaveChangesAsync(saveCancellationToken);
            },
            cancellationToken));

        var afterFailure = database.Probe.Commands.Count;
        original.GraphId = 7;
        context.ChangeTracker.DetectChanges();
        var recovered =
            await context.SaveGraphHostChangesAsync(
                context.SaveChangesAsync,
                cancellationToken);

        var stored = await context
            .Set<NativeEdge>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        // Assert
        Assert.IsType<InvalidOperationException>(failure);
        Assert.Contains("part of a key", failure.Message, StringComparison.Ordinal);
        Assert.Equal(0, calls);
        Assert.Equal(commands, afterFailure);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, recovered);
        Assert.Equal(7, stored.GraphId);
        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>A caught EF preparation failure poisons the group and restores its earlier graph child.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task ExecuteAsync_CaughtHostKeyPreparationFailure_PreservesPrimaryAndRestoresGroup(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken, original: true);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var original = await context
            .Set<NativeEdge>()
            .SingleAsync(cancellationToken);

        var writer = context
            .Graph<GraphLocalEdgeMutationTests.LocalGraph>()
            .InGraph(7L)
            .Mutations();

        Exception? captured = null;
        var calls = 0;

        // Act
        var failure = await Record.ExceptionAsync(() => writer.ExecuteAsync(
            async (children, callbackCancellationToken) =>
            {
                await children.AddEdgeAsync(1L, 3L, callbackCancellationToken);
                original.GraphId = 8;

                // WHY: The awaited mutation or Host-save operation finishes its callback before this context is
                // disposed.
                // ReSharper disable once AccessToDisposedClosure
                captured = await Record.ExceptionAsync(() => context.SaveGraphHostChangesAsync(
                    saveCancellationToken =>
                    {
                        calls++;

                        // WHY: The awaited mutation or Host-save operation finishes its callback before this context is
                        // disposed.
                        // ReSharper disable once AccessToDisposedClosure
                        return context.SaveChangesAsync(saveCancellationToken);
                    },
                    callbackCancellationToken));
            },
            cancellationToken));

        var stored = await context
            .Set<NativeEdge>()
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        // Assert
        var primary = Assert.IsType<InvalidOperationException>(failure);
        Assert.Contains("part of a key", primary.Message, StringComparison.Ordinal);
        Assert.Same(captured, primary);
        Assert.Equal(0, calls);
        Assert.Equal(
            7,
            Assert.Single(stored)
                .GraphId);

        Assert.Equal(
            GraphRollbackDisposition.ScopeRolledBackHostUsable,
            GraphFailures.Inspect(primary)!.Disposition);

        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
