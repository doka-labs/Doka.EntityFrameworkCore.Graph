namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeObservationLifetimeTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>A native metadata loan requires the exact live frame and mapped table of its held range.</summary>
    [Theory]
    [MemberData(nameof(ForeignCases))]
    public async Task BeginNativeMetadataObservation_ForeignFrameOrMetadata_CannotBorrowAGenuineHeldRange(
        string target,
        string foreign
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            context
                .Graph<NativeDirectedGraph>()
                .InGraph(702L)
                .Binding,
            execution,
            boundary,
            cancellationToken);

        var metadata = RequiredMetadata(context);
        using var range = await AcquireRangeAsync(frame, metadata, cancellationToken);
        await using var otherContext = database.CreateContext();
        await using var otherHost = await otherContext.Database.BeginTransactionAsync(cancellationToken);
        var otherExecution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var otherBoundary = new MySqlGraphMutationBoundary();
        await using var otherFrame = await MySqlGraphMutationScope.OpenAsync(
            otherContext
                .Graph<NativeDirectedGraph>()
                .InGraph(702L)
                .Binding,
            otherExecution,
            otherBoundary,
            cancellationToken);

        var otherMetadata = context.Model.FindEntityType(typeof(NativeNode))
            ?? throw new InvalidOperationException("The actual foreign mapped table is absent.");

        // Act
        var rejected = Record.Exception(() =>
        {
            using var invalid = foreign == "frame"

                // WHY: Record.Exception completes this ownership check before either frame or the held range is
                // disposed.
                // ReSharper disable once AccessToDisposedClosure
                ? otherFrame.BeginNativeMetadataObservation(

                    // WHY: The ownership check reads range synchronously, before the frame or range is disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    range,
                    metadata,
                    cancellationToken)

                // WHY: Record.Exception completes this ownership check before either frame or the held range is
                // disposed.
                // ReSharper disable once AccessToDisposedClosure
                : frame.BeginNativeMetadataObservation(

                    // WHY: The ownership check reads range synchronously, before the frame or range is disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    range,
                    otherMetadata,
                    cancellationToken);
        });

        var readyEffect = Record.Exception(frame.RequireEffectBoundary);
        using var valid = frame.BeginNativeMetadataObservation(range, metadata, cancellationToken);
        var pendingEffect = Record.Exception(frame.RequireEffectBoundary);

        // WHY: Release valid and range before the following parent proof/frame finalization (await
        // otherFrame.CompleteAsync(cancellationToken);); otherwise retained child ownership changes the tested
        // completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        valid.Dispose();

        // WHY: The range is released before the parent proof and frame finalization, so no retained child ownership
        // remains.
        // ReSharper disable once DisposeOnUsingVariable
        range.Dispose();
        await otherFrame.CompleteAsync(cancellationToken);

        // WHY: Release otherFrame before the following parent proof/frame finalization (await
        // otherHost.RollbackAsync(cancellationToken);); otherwise retained child ownership changes the tested
        // completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        await otherFrame.DisposeAsync();
        await otherHost.RollbackAsync(cancellationToken);
        await frame.CompleteAsync(cancellationToken);

        // WHY: The Act phase deliberately closes frame before await host.RollbackAsync(cancellationToken); and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        await host.RollbackAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(rejected)
                .Reason);

        Assert.Null(readyEffect);
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(pendingEffect)
                .Reason);

        Assert.True(boundary.CompletionValidated);
        Assert.True(boundary.GatesReleased);
        Assert.True(otherBoundary.GatesReleased);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.False(otherBoundary.EffectsMayHaveDispatched);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0L, otherExecution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
