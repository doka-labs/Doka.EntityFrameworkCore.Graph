namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphTemporaryWorksetTests
{
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task SeedAsync_NativeRounds_PreserveDistinctFrontiersAndRequireClosedPortionsBeforeExchange(
        string target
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

        await SeedLongNodesAsync(database, [1, 2, 3, 4], cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Binding;

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 1000 },
            cancellationToken);

        await using var session = await MySqlGraphSession.OpenAsync(binding, execution, true, cancellationToken);
        var workset = await MySqlGraphTemporaryWorkset<long>.CreateAsync(
            session,
            GraphInstanceKey.Of(7L),
            cancellationToken);

        List<long[]> rounds = [];
        Exception? activeError;
        using var observation = database.Probe.Observe();

        // Act
        await workset.SeedAsync(1, cancellationToken);
        using (var first = await workset.ReadCurrentAsync(2, cancellationToken))
        {
            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            rounds.Add(first!.Nodes.ToArray());
            activeError = await Record.ExceptionAsync(async () => await workset.AdvanceAsync(cancellationToken));
        }

        var firstEnd = await workset.ReadCurrentAsync(2, cancellationToken);
        var newFirst = await workset.AddNextBatchAsync(new long[] { 2, 3, 3, 1 }, cancellationToken);
        var next = await workset.AdvanceAsync(cancellationToken);
        rounds.Add(await DrainAsync(workset, 1, cancellationToken));
        var newSecond = await workset.AddNextBatchAsync(new long[] { 3, 4, 4 }, cancellationToken);
        var last = await workset.AdvanceAsync(cancellationToken);
        rounds.Add(await DrainAsync(workset, 2, cancellationToken));
        var complete = await workset.AdvanceAsync(cancellationToken);
        await workset.DisposeAsync();

        // Assert
        Assert.Equal(new long[] { 1 }, rounds[0]);
        Assert.IsType<InvalidOperationException>(activeError);
        Assert.Null(firstEnd);
        Assert.Equal(2, newFirst);
        Assert.True(next);
        Assert.Equal(new long[] { 2, 3 }, rounds[1]);
        Assert.Equal(1, newSecond);
        Assert.True(last);
        Assert.Equal(new long[] { 4 }, rounds[2]);
        Assert.False(complete);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.All(database.Probe.Commands, command => Assert.True(command.HasTransaction));
        Assert.DoesNotContain(
            database.Probe.Commands,

            // WHY: IgnoreCase follows the current runtime culture; generated regexes fix casing at build time.
            command => Regex.IsMatch(
                command.Sql,
                @"\b(TRUNCATE|ALTER|COMMIT)\b",
                RegexOptions.IgnoreCase));

        Assert.Same(transaction, context.Database.CurrentTransaction);
    }
}
