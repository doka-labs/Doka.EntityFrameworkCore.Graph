namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeOwnerInputDomainTests
{
    /// <summary>Protects dictionary or source-catalog observation against changed, canceled or dead input.</summary>
    [Theory]
    [MemberData(nameof(Faults))]
    public async Task ColumnsAsync_ComparisonMetadata_UsesOriginalReaderAndPreservesFailure(
        string target,
        string mode
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, "text"),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var cleanup = new InvalidOperationException("The actual dictionary Host reader failed during cleanup.");
        var fault = new MetadataFault(mode, operation, cleanup);
        await using var context = database.CreateContext(interceptor: fault);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(InputDomainGraph));
        var source = Source(binding);
        var role = GraphSourceScope.OwnerRole(source);
        var property = role.KeyBinding!.Components[0].Property!.Metadata;
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 4096 },
            operation.Token);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        using var range = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            source.Metadata,
            new Dictionary<IProperty, object?>(),
            cancellationToken);

        using var columns = await ColumnsAsync(frame, binding, source, property, range, cancellationToken);
        var workspace = new MySqlGraphTemporaryWorkspace(
            await MySqlGraphWorksetContext.BorrowAsync(frame, binding, cancellationToken));

        using var input = MySqlGraphOwnerImageInput.Bind(
            frame,
            binding,
            source,
            role,
            GraphSourceKey.Of(new SimpleEdgeKey<long>(1, 2, EdgeKind.Undirected)),
            cancellationToken);

        fault.DisposeInput = input.Dispose;
        fault.DisposeColumns = columns.Dispose;
        fault.Armed = true;
        MySqlGraphNativeColumnFacts.ComparisonDomain? domain = null;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            if (!database.Target.IsMariaDb)
            {
                // WHY: MySQL keeps original parameters and dispatches no dictionary metadata.
                // Exercise its real source-catalog observer while the original input/columns are borrowed.
                using var refreshed = await ColumnsAsync(frame, binding, source, property, range, operation.Token);
            }

            domain = await MySqlGraphNativeColumnFacts.ComparisonDomain.CreateTemporaryAsync(
                frame,
                binding,
                input,
                columns,
                workspace,
                "fault",
                operation.Token);
        });

        using var cleanupClock = TestExecutionPolicy.CreateCleanupWatchdog();
        await workspace.CleanupAsync(cleanupClock.Token);
        domain?.Dispose();

        // WHY: Release input, columns and range before the following parent proof/frame finalization (if (failure is
        // null)); otherwise retained child ownership changes the tested completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        input.Dispose();

        // WHY: The columns is released before the parent proof and frame finalization, so no retained child ownership
        // remains.
        // ReSharper disable once DisposeOnUsingVariable
        columns.Dispose();

        // WHY: The range is released before the parent proof and frame finalization, so no retained child ownership
        // remains.
        // ReSharper disable once DisposeOnUsingVariable
        range.Dispose();
        if (failure is null)
        {
            await frame.CompleteAsync(cleanupClock.Token);
        }
        else
        {
            await frame.CompensateAsync(failure, cleanupClock.Token);
        }

        // Assert
        Assert.True(fault.Entered);
        if (mode == "wrapped")
        {
            Assert.Null(failure);
            Assert.NotNull(domain);
        }
        else
        {
            Assert.NotNull(failure);
            Assert.Null(domain);
            if (mode == "cleanup")
            {
                Assert.Same(cleanup, failure);
            }
            else if (mode == "cancel")
            {
                Assert.IsType<OperationCanceledException>(failure, exactMatch: false);
            }
            else if (mode is "dispose-input" or "dispose-columns")
            {
                Assert.IsType<ObjectDisposedException>(failure);
            }
        }

        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(host, context.Database.CurrentTransaction);
    }
}
