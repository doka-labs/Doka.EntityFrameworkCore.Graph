namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeContinuationTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Checks that a later Current anchor may resume at a physically smaller composite locator.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task OpenEdges_FrontierContinuationOrdersSequenceBeforeLocatorAnd_ReleasesLastPosition(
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
        List<long> actual = [];
        var eof = false;
        using var observation = database.Probe.Observe();
        execution.Retain(1);

        // Act
        await using (var cursor = MySqlGraphWorksetQuery.OpenEdges(
            request,
            source,
            session,
            workset,
            portion!,
            GraphTraversalDirection.Forward))
        {
            for (var page = 0; page < 10; page++)
            {
                using var batch = await cursor.ReadAsync(cancellationToken);

                if (batch is null)
                {
                    eof = true;

                    break;
                }

                for (var index = 0; index < batch.Count; index++)
                {
                    actual.Add(batch[index].EdgeKey);
                }
            }
        }

        execution.Release(1);
        var commands = database.Probe.Commands;

        // WHY: MySQL must reuse its already bound Current row to avoid reopening a temporary table.
        // Its real EF-translated sequence seek therefore has generated parameter names.
        var continued = commands.First(command => native.IsMariaDb
            ? command.Parameters.Any(parameter => parameter.Name.TrimStart('@') == "seek_sequence")
            : command.Sql.Contains("`SeekEdges`", StringComparison.Ordinal)
            && command.Sql.Contains("`Sequence` > @", StringComparison.Ordinal));

        var plan = await ExplainAsync(context, continued, cancellationToken);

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
        Assert.Equal(new long[] { 9 }, initialNodes);
        Assert.Null(initialEnd);
        Assert.True(eof);
        Assert.Equal(
            Enumerable
                .Range(1, 400)
                .Select(value => (long)value),
            actual);

        Assert.Equal(
            400,
            actual
                .Distinct()
                .Count());

        Assert.Equal(400, execution.ExaminedTransitions);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.DoesNotContain(commands, command => command.Sql.Contains("OFFSET", StringComparison.OrdinalIgnoreCase));
        Assert.True(MySqlExplainFacts.HasNativeSelectPlan(plan));
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
        _output.WriteLine("frontier native plan: " + JsonSerializer.Serialize(plan));
    }
}
