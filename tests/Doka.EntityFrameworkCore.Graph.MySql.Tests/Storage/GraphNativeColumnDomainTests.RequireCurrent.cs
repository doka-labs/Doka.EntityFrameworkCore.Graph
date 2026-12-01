namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeColumnDomainTests
{
    /// <summary>A genuine native witness remains tied to the exact frame that observed its columns.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task RequireCurrent_ProtectedColumnWitness_RejectsAnotherGenuineNativeFrame(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await using var otherContext = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        await using var otherHost = await otherContext.Database.BeginTransactionAsync(cancellationToken);
        var definition = GraphBinding.Create(context, typeof(DomainGraph));
        var otherDefinition = GraphBinding.Create(otherContext, typeof(DomainGraph));
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 256 },
            cancellationToken);

        var otherExecution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 256 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            definition,
            execution,
            boundary,
            cancellationToken);

        await using var otherFrame = await MySqlGraphMutationScope.OpenAsync(
            otherDefinition,
            otherExecution,
            new MySqlGraphMutationBoundary(),
            cancellationToken);

        var owner = definition.Descriptor.Sources.Single();
        using var range = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            owner.Metadata,
            new Dictionary<IProperty, object?>(),
            cancellationToken);

        using var columns = await ReadSourceAsync(
            frame,
            definition,
            owner,
            range,
            [owner.Metadata.FindProperty(nameof(DomainOwner.Code))!],
            cancellationToken);

        // Act
        // WHY: Record.Exception finishes this foreign-frame check before either owner or the column witness is
        // disposed.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => columns.RequireCurrent(

            // WHY: Record.Exception reads the other frame synchronously, before either owner is disposed.
            // ReSharper disable once AccessToDisposedClosure
            otherFrame));

        // WHY: Release columns and range before the following parent proof/frame finalization (await
        // frame.CompleteAsync(cancellationToken);); otherwise retained child ownership changes the tested
        // completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        columns.Dispose();

        // WHY: The range is released before the parent proof and frame finalization, so no retained child ownership
        // remains.
        // ReSharper disable once DisposeOnUsingVariable
        range.Dispose();
        await frame.CompleteAsync(cancellationToken);
        await otherFrame.CompleteAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0L, otherExecution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(host, context.Database.CurrentTransaction);
        Assert.Same(otherHost, otherContext.Database.CurrentTransaction);
    }
}
