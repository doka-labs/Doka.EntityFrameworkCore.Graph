namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeObservationLifetimeTests
{
    /// <summary>A copied former loan cannot end a newer observation on the same actual owner.</summary>
    [Theory]
    [MemberData(nameof(OwnerCases))]
    public async Task BeginObservation_DisposingACopiedOldObservation_KeepsTheNewOwnerPending(
        string target,
        string kind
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

        // Act
        using var first = BeginObservation(frame, range, metadata, kind, cancellationToken);
        var copied = first;

        // WHY: The explicit release of first creates the expired/released-owner state tested by the following
        // operation (using var current = BeginObservation(frame, range, metadata, kind, cancellationToken););
        // automatic scope cleanup occurs too late.
        // ReSharper disable once DisposeOnUsingVariable
        first.Dispose();
        using var current = BeginObservation(frame, range, metadata, kind, cancellationToken);
        copied.Dispose();
        frame.Validate(cancellationToken);
        var pendingEffect = Record.Exception(frame.RequireEffectBoundary);

        // WHY: Release current before the following parent proof/frame finalization (var readyEffect =
        // Record.Exception(frame.RequireEffectBoundary);); otherwise retained child ownership changes the tested
        // completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        current.Dispose();
        var readyEffect = Record.Exception(frame.RequireEffectBoundary);

        // WHY: Release range before the following parent proof/frame finalization (await
        // frame.CompleteAsync(cancellationToken);); otherwise retained child ownership changes the tested
        // completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        range.Dispose();
        await frame.CompleteAsync(cancellationToken);

        // WHY: The explicit release of frame creates the expired/released-owner state tested by the following
        // operation (await host.RollbackAsync(cancellationToken);); automatic scope cleanup occurs too late.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        await host.RollbackAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(pendingEffect)
                .Reason);

        Assert.Null(readyEffect);
        Assert.True(boundary.HasQualifiedRollbackMarker);
        Assert.True(boundary.CompletionValidated);
        Assert.True(boundary.GatesReleased);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Failed nested observation entry preserves the original slot and its return token.</summary>
    [Theory]
    [MemberData(nameof(OwnerCases))]
    public async Task BeginObservation_ARejectedNestedObservation_DoesNotReplaceOrStrandItsOriginalOwner(
        string target,
        string kind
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

        // Act
        using var original = BeginObservation(frame, range, metadata, kind, cancellationToken);
        var rejected = Record.Exception(() =>
        {
            using var nested = BeginObservation(

                // WHY: Record.Exception finishes this nested-observation check while the original frame and range are
                // still owned.
                // ReSharper disable once AccessToDisposedClosure
                frame,

                // WHY: Record.Exception finishes this nested-observation check while the original frame and range are
                // still owned.
                // ReSharper disable once AccessToDisposedClosure
                range,
                metadata,
                kind == "scalar"
                    ? "metadata"
                    : "scalar",
                cancellationToken);
        });

        frame.Validate(cancellationToken);
        var pendingEffect = Record.Exception(frame.RequireEffectBoundary);

        // WHY: Release original before the following parent proof/frame finalization (var readyEffect =
        // Record.Exception(frame.RequireEffectBoundary);); otherwise retained child ownership changes the tested
        // completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        original.Dispose();
        var readyEffect = Record.Exception(frame.RequireEffectBoundary);

        // WHY: Release range before the following parent proof/frame finalization (await
        // frame.CompleteAsync(cancellationToken);); otherwise retained child ownership changes the tested
        // completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        range.Dispose();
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

        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(pendingEffect)
                .Reason);

        Assert.Null(readyEffect);
        Assert.True(boundary.CompletionValidated);
        Assert.True(boundary.GatesReleased);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
