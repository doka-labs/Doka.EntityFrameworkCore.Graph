namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphBroadWorksetTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Preserves native duplicate proofs and cleanup at budget or cancellation boundaries.</summary>
    /// <param name="target">The native database target.</param>
    /// <param name="installed">Whether worksets use explicitly installed tables.</param>
    /// <param name="broadScope">Whether the graph scope is also unbounded.</param>
    /// <param name="cancel">Whether the operation fails through cancellation instead of its state budget.</param>
    [Theory]
    [MemberData(nameof(FailureCases))]
    public async Task CancelAsync_BroadWorksetBudgetAndCancellationFailures_PreserveCleanup(
        string target,
        bool installed,
        bool broadScope,
        bool cancel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, installed, broadScope),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var values = Values(await ScalarAsync(context, "SELECT @@max_sort_length AS `Value`", cancellationToken));
        var binding = GraphBinding.Create(
            context,
            broadScope
                ? typeof(BroadScopeGraph)
                : typeof(BroadNodeGraph));

        var execution = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxRetainedSearchStates = cancel switch
                {
                    true => 1000,
                    _ when installed => 5,
                    _ => 4,
                },
            },
            cancellationToken);

        await using var session = await MySqlGraphSession.OpenAsync(binding, execution, true, cancellationToken);
        await using var workset = await OpenAsync(
            session,
            broadScope
                ? GraphInstanceKey.Of(values.Graph)
                : GraphInstanceKey.Of(7L),
            installed,
            cancellationToken);

        await workset.SeedAsync(values.Start, cancellationToken);
        using var canceled = new CancellationTokenSource();
        using var observation = database.Probe.Observe();

        // Act
        long? duplicate = null;
        Exception? failure;

        if (cancel)
        {
            await canceled.CancelAsync();
            failure = await Record.ExceptionAsync(async () => await workset.ReadCurrentAsync(1, canceled.Token));
        }
        else
        {
            duplicate = await workset.AddNextBatchAsync(new[] { values.StartAlias }, cancellationToken);
            failure = await Record.ExceptionAsync(async ()
                => await workset.AddNextBatchAsync(new[] { values.Middle }, cancellationToken));
        }

        var beforeCleanup = database.Probe.Commands;

        // WHY: Dispose the workset before querying installed rows to verify exactly its private ownership was cleaned
        // up.
        // ReSharper disable once DisposeOnUsingVariable
        await workset.DisposeAsync();
        var remaining = installed
            ? await RemainingAsync(context, cancellationToken)
            : 0;

        // Assert
        if (cancel)
        {
            Assert.Equal(
                canceled.Token,
                Assert.IsType<OperationCanceledException>(failure, exactMatch: false)
                    .CancellationToken);
        }
        else
        {
            Assert.Equal(0, duplicate);
            Assert.Equal(
                GraphBudgetKind.RetainedSearchStates,
                Assert.IsType<GraphBudgetExceededException>(failure)
                    .Budget);
        }

        Assert.DoesNotContain(
            beforeCleanup,

            // WHY: IgnoreCase follows the current runtime culture; generated regexes fix casing at build time.
            command => Regex.IsMatch(command.Sql, @"^\s*(INSERT|UPDATE|DELETE)\b", RegexOptions.IgnoreCase));

        Assert.Equal(0, remaining);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }
}
