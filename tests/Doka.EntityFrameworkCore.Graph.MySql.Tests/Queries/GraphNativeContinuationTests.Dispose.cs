namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeContinuationTests
{
    /// <summary>Checks that Dispose on a partly read native cursor releases what DisposeAsync releases.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task Dispose_PartlyReadNativeEdgeCursor_ReleasesItsPositionAndRejectsLaterReads(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var native = MariaDbTarget
            .Selected()
            .Single(selected => selected.Alias == target);

        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, "composite", native.IsMariaDb),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, "composite", 385, false, cancellationToken);
        await using var context = CreateContext(database, "composite");
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var execution = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxExaminedTransitions = 385,
                MaxRetainedSearchStates = 10000,
            },
            cancellationToken);

        await using var source = new MySqlGraphReadSource<long, long, long>(Request(context));
        await source.InspectNodeAsync(1, execution, cancellationToken);
        execution.Retain(1);
        var cursor = await source.OpenEdgesAsync(1, GraphTraversalDirection.Forward, execution, cancellationToken);

        using (var first = await cursor.ReadAsync(cancellationToken))
        {
            Assert.NotNull(first);
        }

        // Act
        var disposable = Assert.IsAssignableFrom<IDisposable>(cursor);
        disposable.Dispose();
        disposable.Dispose();
        await cursor.DisposeAsync();

        var failure = await Record.ExceptionAsync(async () => await cursor.ReadAsync(cancellationToken));
        execution.Release(1);

        // WHY: The source is released before the retained-state and closed-reader results are checked.
        // ReSharper disable once DisposeOnUsingVariable
        await source.DisposeAsync();

        // Assert
        Assert.IsType<ObjectDisposedException>(failure);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    /// <summary>Checks that Dispose on a partly read frontier cursor releases what DisposeAsync releases.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task Dispose_PartlyReadFrontierCursor_ReleasesItsPositionAndRejectsLaterReads(
        string target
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

        await SeedAsync(database, "frontier", 385, true, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var execution = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxExaminedTransitions = 400,
                MaxRetainedSearchStates = 10000,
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

        // WHY: The frontier consumes the seeded generation and then its end, releasing each portion before the next
        // read, before the next batch can advance it.
        var initial = await workset.ReadCurrentAsync(2, cancellationToken);
        initial?.Dispose();
        using var initialEnd = await workset.ReadCurrentAsync(2, cancellationToken);
        await workset.AddNextBatchAsync(new long[] { 1, 2 }, cancellationToken);
        await workset.AdvanceAsync(cancellationToken);
        using var portion = await workset.ReadCurrentAsync(2, cancellationToken);
        execution.Retain(1);
        var cursor = MySqlGraphWorksetQuery.OpenEdges(
            request,
            source,
            session,
            workset,
            portion!,
            GraphTraversalDirection.Forward);

        using (var first = await cursor.ReadAsync(cancellationToken))
        {
            Assert.NotNull(first);
        }

        // Act
        var disposable = Assert.IsAssignableFrom<IDisposable>(cursor);
        disposable.Dispose();
        disposable.Dispose();
        await cursor.DisposeAsync();

        var failure = await Record.ExceptionAsync(async () => await cursor.ReadAsync(cancellationToken));
        execution.Release(1);

        // WHY: The portion is released before the retained-state and closed-reader results are checked.
        // ReSharper disable once DisposeOnUsingVariable
        portion!.Dispose();

        // WHY: The workset is released before the retained-state and closed-reader results are checked.
        // ReSharper disable once DisposeOnUsingVariable
        await workset.DisposeAsync();

        // WHY: The source is released before the retained-state and closed-reader results are checked.
        // ReSharper disable once DisposeOnUsingVariable
        await source.DisposeAsync();

        // Assert
        Assert.IsType<ObjectDisposedException>(failure);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }
}
