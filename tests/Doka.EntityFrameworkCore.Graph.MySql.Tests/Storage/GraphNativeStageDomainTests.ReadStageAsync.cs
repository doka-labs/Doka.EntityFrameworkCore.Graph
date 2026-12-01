namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeStageDomainTests
{
    /// <summary>A genuine CREATE receipt cannot certify a different field and index image.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ReadStageAsync_OwnedWrong_CreateImageNeverSuppliesStagedFieldPermission(
        string target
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

        var wrong = await workspace.CreateRoleAsync("wrong", "`Only` BIGINT NOT NULL", cancellationToken);
        using var table = MySqlGraphObservedTable.FromTemporary(frame, binding, wrong);
        MySqlGraphNativeColumnFacts.StageDomains? domains = null;
        using var observed = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            domains = await MySqlGraphNativeColumnFacts.ReadStageAsync(
                frame,
                binding,
                table,
                layout,
                source,
                cancellationToken);
        });

        await workspace.CleanupAsync(cancellationToken);

        // WHY: Release source and range before the following parent proof/frame finalization (await
        // frame.CompensateAsync(); otherwise retained child ownership changes the tested completion/accounting
        // boundary.
        // ReSharper disable once DisposeOnUsingVariable
        source.Dispose();

        // WHY: The range is released before the parent proof and frame finalization, so no retained child ownership
        // remains.
        // ReSharper disable once DisposeOnUsingVariable
        range.Dispose();
        await frame.CompensateAsync(
            failure ?? throw new InvalidOperationException("The wrong image qualified."),
            cancellationToken);

        // Assert
        Assert.Null(domains);
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql.StartsWith(
                "SHOW ",
                StringComparison.Ordinal));

        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
