namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphTraversalAdmissionTests
{
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task Observe_ReusedQueryDescriptions_BindFreshCaptureValuesBetweenCompletedLogicalCalls(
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

        await GraphDirectReadTests.SeedLiteralAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        long maximumAllowed = 3;
        var query = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()

            // WHY: The test changes this bound between completed calls to verify that each execution reads current
            // values.
            // ReSharper disable once AccessToModifiedClosure
            .WhereTraversalNodes(node => node.Key <= maximumAllowed)
            .ReachabilityBetween(1, 4);

        bool first;
        IReadOnlyList<NativeCommandObservation> firstCommands;

        // Act
        using (database.Probe.Observe())
        {
            first = await query.ExecuteAsync(cancellationToken);
            firstCommands = database.Probe.Commands;
        }

        maximumAllowed = 4;
        bool second;
        IReadOnlyList<NativeCommandObservation> secondCommands;

        using (database.Probe.Observe())
        {
            second = await query.ExecuteAsync(cancellationToken);
            secondCommands = database.Probe.Commands;
        }

        // Assert
        Assert.False(first);
        Assert.True(second);

        foreach (var call in new[] { (Maximum: 3L, Commands: firstCommands), (Maximum: 4L, Commands: secondCommands) })
        {
            var userParameters = call
                .Commands
                .Where(command => command.Sql.Contains("`NativeNodes`", StringComparison.Ordinal))
                .SelectMany(command => command
                    .Parameters
                    .Where(parameter => parameter.Name.Contains(nameof(maximumAllowed), StringComparison.Ordinal))
                    .Select(parameter => (command.Sql, Parameter: parameter)))
                .ToArray();

            Assert.NotEmpty(userParameters);
            Assert.All(
                userParameters,
                observed =>
                {
                    Assert.Contains(observed.Parameter.Name, observed.Sql, StringComparison.Ordinal);
                    Assert.Equal(DbType.Int64, observed.Parameter.DbType);
                    Assert.Equal("Int64", observed.Parameter.NativeType);
                    Assert.Equal(call.Maximum, Assert.IsType<long>(observed.Parameter.Value));
                });
        }

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }
}
