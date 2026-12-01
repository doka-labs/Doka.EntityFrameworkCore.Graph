namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeStageDomainTests
{
    private const string Header = "The original staging header has an unexpected field or native producer.";
    private const string MissingIndex = "The actual staging inventory is missing a complete required native index.";
    private const string UnknownIndex = "The actual staging inventory has an unknown index or native table address.";
    private const string IndexShape = "An actual staging index is not its complete ordered full-value native tuple.";

    public static TheoryData<string, string, string> HostAlterations()
    {
        var cases = new TheoryData<string, string, string>();

        foreach (var target in GraphDirectReadTests.SelectedTargets)
        {
            cases.Add(target, "ALTER TABLE {0} ADD COLUMN `Extra` int NULL", Header);
            cases.Add(target, "ALTER TABLE {0} DROP INDEX `Canonical`", MissingIndex);
            cases.Add(target, "ALTER TABLE {0} ADD INDEX `Extra` (`Sequence`)", UnknownIndex);
            cases.Add(target, "ALTER TABLE {0} DROP INDEX `Source`, ADD INDEX `Source` (`L0`)", IndexShape);
            cases.Add(target, "ALTER TABLE {0} DROP INDEX `Canonical`, ADD INDEX `Canonical` (`P0`(8))", IndexShape);
            cases.Add(target, "ALTER TABLE {0} DROP INDEX `Canonical`, ADD INDEX `Canonical` (`P0` DESC)", IndexShape);
            cases.Add(
                target,
                target.Data.StartsWith("mariadb", StringComparison.Ordinal)
                    ? "ALTER TABLE {0} ALTER INDEX `Canonical` IGNORED"
                    : "ALTER TABLE {0} ALTER INDEX `Canonical` INVISIBLE",
                IndexShape);
        }

        return cases;
    }

    /// <summary>
    /// A Host that changes Graph's own temporary stage in the same session before Graph inspects it is rejected: an
    /// extra column, a missing or additional index, a non-unique, prefix, descending, invisible or ignored index all
    /// differ from the planned complete ordered full-value stage, so no stage domain is published.
    /// </summary>
    [Theory]
    [MemberData(nameof(HostAlterations))]
    public async Task CreateTemporaryAsync_HostAlteredStage_IsRejected(
        string target,
        string alteration,
        string message
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, "varchar"),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var fault = new StageFault("alter", operation, new InvalidOperationException("Unused cleanup."))
        {
            Alteration = alteration,
        };

        await using var context = database.CreateContext(interceptor: fault);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(StageGraph<string>));
        var layout = Layout(binding);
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
            layout.Source.Metadata,
            new Dictionary<IProperty, object?>(),
            cancellationToken);

        using var source = await ColumnsAsync(frame, binding, layout, range, cancellationToken);
        var workspace = new MySqlGraphTemporaryWorkspace(
            await MySqlGraphWorksetContext.BorrowAsync(frame, binding, cancellationToken));

        MySqlGraphNativeColumnFacts.StageDomains? domains = null;
        fault.Armed = true;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            domains = await MySqlGraphNativeColumnFacts.StageDomains.CreateTemporaryAsync(
                frame,
                binding,
                layout,
                source,
                workspace,
                "altered",
                operation.Token);
        });

        fault.Armed = false;
        await workspace.CleanupAsync(cancellationToken);

        // WHY: Release source and range before the frame finalization; retained child ownership would otherwise change
        // the tested completion and accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        source.Dispose();

        // WHY: The range is released before the frame finalization, so no retained child ownership remains.
        // ReSharper disable once DisposeOnUsingVariable
        range.Dispose();
        await frame.CompensateAsync(
            failure ?? throw new InvalidOperationException("The altered stage qualified."),
            cancellationToken);

        // Assert
        Assert.True(fault.Entered);
        Assert.Null(domains);
        var rejected = Assert.IsType<GraphQueryException>(failure);
        Assert.Equal(GraphQueryFailureReason.UnsupportedCombination, rejected.Reason);
        Assert.Equal(message, rejected.Message);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Same(host, context.Database.CurrentTransaction);
    }
}
