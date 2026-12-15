namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphDirectReadTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task Observe_CorrespondingContainsQueries_KeepSqlShapeAndTypedParametersForDistinctAndEqualKeys(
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

        await using (var seed = database.CreateContext())
        {
            seed.AddRange(
                new NativeGraphInstance { Id = 7 },
                new NativeGraphInstance { Id = 8 },
                new NativeGraphInstance { Id = 33 });

            seed.AddRange(
                new NativeNode
                {
                    GraphId = 7,
                    Id = 11,
                },
                new NativeNode
                {
                    GraphId = 7,
                    Id = 22,
                },
                new NativeNode
                {
                    GraphId = 8,
                    Id = 23,
                },
                new NativeNode
                {
                    GraphId = 33,
                    Id = 33,
                });

            await seed.SaveChangesAsync(cancellationToken);
        }

        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var inputs = new (long Graph, long Node, bool Expected)[] { (7, 11, true), (8, 22, false), (33, 33, true) };
        var observed =
            new List<(long Graph, long Node, bool Expected, bool Actual, IReadOnlyList<NativeCommandObservation>
                Commands)>();

        // Act
        foreach (var input in inputs)
        {
            using var observation = database.Probe.Observe();
            var scope = context
                .Graph<NativeDirectedGraph>()
                .InGraph(input.Graph)
                .Structural();

            var actual = await scope.ContainsNodeAsync(input.Node, cancellationToken);
            observed.Add((input.Graph, input.Node, input.Expected, actual, database.Probe.Commands));
        }

        // Assert
        var firstGraph = Assert.Single(
            observed[0].Commands,
            command => command.Sql.Contains("`NativeGraphs`", StringComparison.Ordinal));

        var firstNode = Assert.Single(
            observed[0].Commands,
            command => command.Sql.Contains("`NativeNodes`", StringComparison.Ordinal));

        // WHY: Assert each captured graph and node observation against its paired commands.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var observationIndex = 0; observationIndex < observed.Count; observationIndex++)
        {
            var item = observed[observationIndex];
            var graph = Assert.Single(
                item.Commands,
                command => command.Sql.Contains("`NativeGraphs`", StringComparison.Ordinal));

            var node = Assert.Single(
                item.Commands,
                command => command.Sql.Contains("`NativeNodes`", StringComparison.Ordinal));

            var graphParameter = Assert.Single(graph.Parameters, parameter => parameter.DbType == DbType.Int64);
            var nodeParameters = node
                .Parameters
                .Where(parameter => parameter.DbType == DbType.Int64)
                .ToArray();

            Assert.Equal(item.Expected, item.Actual);
            Assert.Equal(firstGraph.Sql, graph.Sql);
            Assert.Equal(firstNode.Sql, node.Sql);
            Assert.Equal(item.Graph, Assert.IsType<long>(graphParameter.Value));
            Assert.Equal("Int64", graphParameter.NativeType);
            Assert.Collection(
                nodeParameters,
                parameter => Assert.Equal("Int64", parameter.NativeType),
                parameter => Assert.Equal("Int64", parameter.NativeType));

            Assert.Equal(
                new[] { item.Graph, item.Node }.Order(),
                nodeParameters
                    .Select(parameter => Assert.IsType<long>(parameter.Value))
                    .Order());

            Assert.Equal(
                nodeParameters.Length,
                nodeParameters
                    .Select(parameter => parameter.Name)
                    .Distinct(StringComparer.Ordinal)
                    .Count());

            _output.WriteLine(graph.Sql);
            _output.WriteLine(JsonSerializer.Serialize(graph.Parameters));
            _output.WriteLine(node.Sql);
            _output.WriteLine(JsonSerializer.Serialize(node.Parameters));
        }

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }
}
