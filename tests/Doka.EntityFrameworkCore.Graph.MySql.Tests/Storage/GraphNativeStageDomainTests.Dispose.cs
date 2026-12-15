namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeStageDomainTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Checks exact actual owners after successful qualification rather than caller shape flags.</summary>
    [Theory]
    [MemberData(nameof(Lifetimes))]
    public async Task Dispose_StageDomains_RejectForeignPropertiesOrRevokedActualOwners(
        string target,
        string mode
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, "varchar"),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(StageGraph<string>));
        var layout = Layout(binding);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 4096 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        using var range = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            layout.Source.Metadata,
            new Dictionary<IProperty, object?>(),
            cancellationToken);

        using var source = await ColumnsAsync(frame, binding, layout, range, cancellationToken);
        var workspace = new MySqlGraphTemporaryWorkspace(
            await MySqlGraphWorksetContext.BorrowAsync(frame, binding, cancellationToken));

        using var domains = await MySqlGraphNativeColumnFacts.StageDomains.CreateTemporaryAsync(
            frame,
            binding,
            layout,
            source,
            workspace,
            "lifetime",
            cancellationToken);

        await using var otherContext = database.CreateContext();
        await using var otherHost = await otherContext.Database.BeginTransactionAsync(cancellationToken);
        var otherExecution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 64 },
            cancellationToken);

        var otherBinding = GraphBinding.Create(otherContext, typeof(StageGraph<string>));
        await using var otherFrame = await MySqlGraphMutationScope.OpenAsync(
            otherBinding,
            otherExecution,
            new MySqlGraphMutationBoundary(),
            cancellationToken);

        // Act
        if (mode is "source-disposed")
        {
            // WHY: Source is explicitly released at the selected test transition and again on the final
            // cleanup/idempotence path (2 source call sites); keep the transition and the failure-path using owner.
            // ReSharper disable once DisposeOnUsingVariable
            source.Dispose();
        }

        if (mode is "table-disposed")
        {
            domains.Table.Dispose();
        }

        if (mode is "domains-disposed")
        {
            // WHY: Domains is explicitly released at the selected test transition and again on the final
            // cleanup/idempotence path (2 source call sites); keep the transition and the failure-path using owner.
            // ReSharper disable once DisposeOnUsingVariable
            domains.Dispose();
        }

        if (mode is "rollback")
        {
            await workspace.CleanupAsync(cancellationToken);
            await frame.CompensateAsync(
                new InvalidOperationException("Controlled stage compensation."),
                cancellationToken);
        }

        // WHY: The synchronous field probe intentionally submits the expired or foreign ownership witness.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => domains.RequireField(
            mode is "frame"

                // WHY: The synchronous field probe intentionally submits the expired or foreign ownership witness.
                // ReSharper disable once AccessToDisposedClosure
                ? otherFrame

                // WHY: The synchronous field probe intentionally submits the expired or foreign ownership witness.
                // ReSharper disable once AccessToDisposedClosure
                : frame,
            mode is "binding"
                ? otherBinding
                : binding,

            // WHY: The synchronous field probe intentionally submits the expired or foreign ownership witness.
            // ReSharper disable once AccessToDisposedClosure
            domains.Table,
            mode is "layout"
                ? Layout(binding)
                : layout,
            layout.Fields[0].Origin,
            mode is "field"
                ? layout.Fields[^1].Carrier
                : layout.Fields[0].Carrier));

        await workspace.CleanupAsync(cancellationToken);

        // WHY: Domains and source is explicitly released at the selected test transition and again on the final
        // cleanup/idempotence path (2 source call sites); keep the transition and the failure-path using owner.
        // ReSharper disable once DisposeOnUsingVariable
        domains.Dispose();

        // WHY: The test releases the source at the selected transition; final cleanup then checks idempotence.
        // ReSharper disable once DisposeOnUsingVariable
        source.Dispose();

        // WHY: Release range before the following parent proof/frame finalization (if (mode is not "rollback"));
        // otherwise retained child ownership changes the tested completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        range.Dispose();
        if (mode is not "rollback")
        {
            await frame.CompleteAsync(cancellationToken);
        }

        await otherFrame.CompleteAsync(cancellationToken);

        // Assert
        Assert.NotNull(failure);
        if (mode.EndsWith("disposed", StringComparison.Ordinal))
        {
            Assert.IsType<ObjectDisposedException>(failure);
        }
        else if (mode is "field")
        {
            Assert.Equal(
                GraphQueryFailureReason.UnsupportedCombination,
                Assert.IsType<GraphQueryException>(failure)
                    .Reason);
        }
        else if (mode is not "rollback")
        {
            Assert.Equal(
                GraphMutationRejectionReason.StateInvariantViolation,
                Assert.IsType<GraphMutationRejectedException>(failure)
                    .Reason);
        }

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0L, otherExecution.RetainedRecords);
    }
}
