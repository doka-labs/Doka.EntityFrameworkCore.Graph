namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphWorksetReaderCleanupTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Preserves ordered failures, closes the actual reader and rejects pre-qualification writes.</summary>
    [Theory]
    [MemberData(nameof(ObservationFailures))]
    public async Task CreateAsync_NativeObservations_PreserveBodyAndCleanupFailuresWithoutRetainingTheReader(
        string target,
        string stage,
        string schedule
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var installed = stage is "indexes" or "owner";
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            installed
                ? NativeGraphDefinitions.ConfigureInstalledComposite
                : NativeGraphDefinitions.ConfigureComposite,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var primary = ReadFailure(schedule);
        var cleanup = new InvalidOperationException("Independent native workset reader cleanup failure.");
        var interceptor = new WorksetReaderFault(stage, primary, cleanup, schedule == "empty");
        await using var context = database.CreateContext(interceptor: interceptor);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = context
            .Graph<NativeCompositeGraph>()
            .InGraph(new NativeScopeKey(1, 7));

        var execution = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxRetainedSearchStates = stage == "visited"
                    ? 5
                    : 1000,
            },
            cancellationToken);

        await using var session = await MySqlGraphSession.OpenAsync(graph.Binding, execution, true, cancellationToken);
        GraphWorkset<NativeNodeKey>? workset = null;

        if (stage is "warnings" or "visited")
        {
            workset = await MySqlGraphTemporaryWorkset<NativeNodeKey>.CreateAsync(
                session,
                GraphInstanceKey.Of(new NativeScopeKey(1, 7)),
                cancellationToken);

            if (stage == "visited")
            {
                // WHY: Three retained rows leave no capacity for staging and select the real existence proof.
                await workset.SeedAsync(new NativeNodeKey(1, "a"), cancellationToken);
            }
        }

        using var observation = database.Probe.Observe();
        interceptor.Armed = true;

        // Act
        var error = await Record.ExceptionAsync(async () =>
        {
            switch (stage)
            {
                case "indexes" or "owner":
                    workset = await MySqlGraphInstalledWorkset<NativeNodeKey>.CreateAsync(
                        session,
                        GraphInstanceKey.Of(new NativeScopeKey(1, 7)),
                        cancellationToken);

                    break;
                case "width":
                    workset = await MySqlGraphTemporaryWorkset<NativeNodeKey>.CreateAsync(
                        session,
                        GraphInstanceKey.Of(new NativeScopeKey(1, 7)),
                        cancellationToken);

                    break;
                case "warnings":
                    await workset!.SeedAsync(new NativeNodeKey(1, "a"), cancellationToken);

                    break;
                case "visited":
                    await workset!.AddNextBatchAsync(new NativeNodeKey[] { new(1, "a") }, cancellationToken);

                    break;
                default:
                    throw new InvalidOperationException("Unknown native workset observation stage.");
            }
        });

        var operationCommands = database.Probe.Commands.ToArray();
        var reuse = stage == "warnings"
            ? await Record.ExceptionAsync(async ()
                => await workset!.SeedAsync(new NativeNodeKey(2, "b"), cancellationToken))
            : null;

        var disposal = workset is null
            ? null
            : await Record.ExceptionAsync(async () => await workset.DisposeAsync());

        var live = await ScalarAsync(context, "SELECT 1", cancellationToken);

        // Assert
        AssertObservation(error, primary, cleanup, stage, schedule);
        var reader = Assert.IsType<WorksetFaultReader>(interceptor.Reader);
        Assert.True(reader.NativeReadStarted);
        Assert.True(reader.InnerDisposed);
        Assert.Equal(1, reader.DisposalCount);
        Assert.Null(disposal);
        Assert.Equal(1, live);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Same(transaction, context.Database.CurrentTransaction);

        if (stage is "indexes" or "owner" or "width")
        {
            Assert.Null(workset);
            Assert.DoesNotContain(
                operationCommands,
                command => command.Sql.StartsWith("INSERT INTO ", StringComparison.Ordinal)
                    || command.Sql.StartsWith("CREATE TEMPORARY TABLE ", StringComparison.Ordinal));
        }

        if (stage == "warnings")
        {
            Assert.Equal(
                GraphQueryFailureReason.InvalidRequest,
                Assert.IsType<GraphQueryException>(reuse)
                    .Reason);

            Assert.Single(
                operationCommands,
                command => command.Sql.StartsWith("INSERT INTO ", StringComparison.Ordinal));

            var native = Assert.IsType<MySqlGraphWorkset<NativeNodeKey>>(workset, exactMatch: false);
            Assert.False(native.RequiresHostAbort);
            Assert.False(native.RequiresSessionDiscard);
        }
    }
}
