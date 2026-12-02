namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class SharedTableReadBasisTests
{
    /// <summary>Cancellation of a genuinely returned pending source reader closes its actual native owner.</summary>
    [Theory]
    [MemberData(nameof(Populations))]
    public async Task WaitAsync_PendingSharedReaderCancellation_PreservesOwnership(
        string target,
        bool required
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, required, false, false, cancellationToken);
        var barrier = new SourceBarrier();
        await using var context = database.CreateContext(interceptor: barrier);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        using var interrupted = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(SharedGraph));
        var source = binding.Descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Edge);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 4096 },
            interrupted.Token);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            interrupted.Token);

        using var scope = await MySqlGraphWriteProtection.InspectAsync(
            frame,
            binding,
            7L,
            [source],
            null,
            interrupted.Token);

        using var current = scope.OpenSource(source);
        barrier.Armed = true;
        var pending = current
            .ReadAsync(1, interrupted.Token)
            .AsTask();

        // WHY: Arrange declares the results that Act assigns, partly inside try blocks or closures, and Assert reads.
        // ReSharper disable once JoinDeclarationAndInitializer
        Exception? failure;

        // Act
        try
        {
            await barrier.Reached.WaitAsync(cancellationToken);
            Assert.False(pending.IsCompleted);
            Assert.True(database.Probe.OpenReaders > 0);

            // WHY: The test synchronously interrupts the pending native actor before releasing or inspecting cleanup.
            // ReSharper disable once MethodHasAsyncOverload
            interrupted.Cancel();
        }
        finally
        {
            barrier.Release();
        }

        failure = await Record.ExceptionAsync(async () =>
        {
            using var page = await pending;
        });

        // WHY: Release current and scope before the following parent proof/frame finalization (await
        // frame.CompensateAsync(); otherwise retained child ownership changes the tested completion/accounting
        // boundary.
        // ReSharper disable once DisposeOnUsingVariable
        current.Dispose();

        // WHY: The scope is released before the parent proof and frame finalization, so no retained child ownership
        // remains.
        // ReSharper disable once DisposeOnUsingVariable
        scope.Dispose();
        await frame.CompensateAsync(
            failure ?? throw new InvalidOperationException("Pending cancellation was lost."),
            CancellationToken.None);

        // Assert
        Assert.Equal(
            interrupted.Token,
            Assert.IsType<OperationCanceledException>(failure, exactMatch: false)
                .CancellationToken);

        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }
}
