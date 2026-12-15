namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeContinuationTests
{
    /// <summary>Checks the real old/new position overlap with only one native original per page.</summary>
    [Theory]
    [MemberData(nameof(TightCaps))]
    public async Task
        ReadTightCursorAsync_DirectTightCap_AccountsForOneHeldPositionAndDeniesUnreservedNextMaterialization(
            string target,
            bool sufficient
        )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var native = MariaDbTarget
            .Selected()
            .Single(selected => selected.Alias == target);

        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, "frontier", native.IsMariaDb),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedTightGraphAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        // WHY: A cursor owns one record. Candidate, admission and returned batches each own
        // one row plus one administrator. Replacement temporarily owns old and new positions: 1 + 6 + 2 = 9.
        var execution = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxExaminedTransitions = 3,
                MaxRetainedSearchStates = sufficient
                    ? 9
                    : 8,
            },
            cancellationToken);

        await using var source = new MySqlGraphReadSource<long, long, long>(Request(context));
        await source.InspectNodeAsync(1, execution, cancellationToken);
        var beforeCursor = execution.RetainedRecords;
        execution.Retain(1);
        await using var cursor = await source.OpenEdgesAsync(
            1,
            GraphTraversalDirection.Forward,
            execution,
            cancellationToken);

        using var observation = database.Probe.Observe();

        // Act
        var actual = await ReadTightCursorAsync(cursor, execution, database.Probe, cancellationToken);
        execution.Release(1);

        // WHY: Release continuation cursor/source/workset ownership before checking bounded retained-state and
        // closed-reader results.
        // ReSharper disable once DisposeOnUsingVariable
        await source.DisposeAsync();

        // Assert
        AssertTightCompletion(actual, sufficient);
        Assert.Equal(0, beforeCursor);
        Assert.Equal(
            sufficient
                ? [1, 2, 3]
                : [1],
            actual.Values);

        Assert.Equal(
            sufficient
                ? 3
                : 1,
            execution.ExaminedTransitions);

        Assert.Equal(
            Enumerable.Repeat(
                2L,
                sufficient
                    ? 3
                    : 1),
            actual.HeldAfterBatches);

        Assert.Equal(
            sufficient
                ? 1
                : 2,
            actual.BeforeCursorDispose);

        Assert.Equal(1, actual.AfterCursorDispose);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Counts workspace rows, the live Current portion and both positions independently.</summary>
    [Theory]
    [MemberData(nameof(TightCaps))]
    public async Task ReadTightCursorAsync_FrontierTightCap_AccountsForRealWorkspacePortionAndPosition(
        string target,
        bool sufficient
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var native = MariaDbTarget
            .Selected()
            .Single(selected => selected.Alias == target);

        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, "frontier", native.IsMariaDb),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedTightGraphAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        // WHY: Workspace owner + three Visited + two Current rows own six records. The live
        // two-node portion owns three; cursor one, pipeline six and old/new positions two: 6 + 3 + 1 + 6 + 2 = 18.
        var execution = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxExaminedTransitions = 5,
                MaxRetainedSearchStates = sufficient
                    ? 18
                    : 17,
            },
            cancellationToken);

        var request = Request(context);
        await using var source = new MySqlGraphReadSource<long, long, long>(request);
        await source.InspectNodeAsync(1, execution, cancellationToken);
        var session = source.GetInitializedSession(execution, cancellationToken);
        await using var workset = await MySqlGraphTemporaryWorkset<long>.CreateAsync(
            session,
            GraphInstanceKey.Of(7L),
            cancellationToken);

        await workset.SeedAsync(9, cancellationToken);
        long[] initialNodes;

        using (var initial = await workset.ReadCurrentAsync(2, cancellationToken))
        {
            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            initialNodes = initial!.Nodes.ToArray();
        }

        using var initialEnd = await workset.ReadCurrentAsync(2, cancellationToken);
        await workset.AddNextBatchAsync(new long[] { 1, 2 }, cancellationToken);
        await workset.AdvanceAsync(cancellationToken);
        using var portion = await workset.ReadCurrentAsync(2, cancellationToken);
        var beforeCursor = execution.RetainedRecords;
        execution.Retain(1);
        await using var cursor = MySqlGraphWorksetQuery.OpenEdges(
            request,
            source,
            session,
            workset,
            portion!,
            GraphTraversalDirection.Forward);

        using var observation = database.Probe.Observe();

        // Act
        var actual = await ReadTightCursorAsync(cursor, execution, database.Probe, cancellationToken);
        execution.Release(1);

        // WHY: Release continuation cursor/source/workset ownership before checking bounded retained-state and
        // closed-reader results.
        // ReSharper disable once DisposeOnUsingVariable
        portion!.Dispose();

        // WHY: The workset is released before the retained-state and closed-reader results are checked.
        // ReSharper disable once DisposeOnUsingVariable
        await workset.DisposeAsync();

        // WHY: The source is released before the retained-state and closed-reader results are checked.
        // ReSharper disable once DisposeOnUsingVariable
        await source.DisposeAsync();

        // Assert
        AssertTightCompletion(actual, sufficient);
        Assert.Equal(new long[] { 9 }, initialNodes);
        Assert.Null(initialEnd);
        Assert.Equal(9, beforeCursor);
        Assert.Equal(
            sufficient
                ?
                [
                    1,
                    2,
                    3,
                    4,
                    5,
                ]
                : [1],
            actual.Values);

        Assert.Equal(
            sufficient
                ? 5
                : 1,
            execution.ExaminedTransitions);

        Assert.Equal(
            Enumerable.Repeat(
                11L,
                sufficient
                    ? 5
                    : 1),
            actual.HeldAfterBatches);

        Assert.Equal(
            sufficient
                ? 10
                : 11,
            actual.BeforeCursorDispose);

        Assert.Equal(10, actual.AfterCursorDispose);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }
}
