namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphDirectReadTests
{
    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task ContainsNodeAsync_ContainsNode_ReadsAnOwnedNativeGraph(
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
            seed.Add(new NativeGraphInstance { Id = 7 });
            seed.Add(
                new NativeNode
                {
                    GraphId = 7,
                    Id = 11,
                    Enabled = true,
                    Payload = "This unrelated host payload must not be materialized by ContainsNode.",
                });

            await seed.SaveChangesAsync(cancellationToken);
        }

        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var scope = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural();

        using var observation = database.Probe.Observe();

        // Act
        var exists = await scope.ContainsNodeAsync(11, cancellationToken);
        var commands = database.Probe.Commands;
        var openReaders = database.Probe.OpenReaders;
        var constructions = database.Probe.HostConstructions;
        var materializations = database.Probe.HostMaterializations;
        _output.WriteLine(JsonSerializer.Serialize(database.Target));
        _output.WriteLine(JsonSerializer.Serialize(database.ServerFacts));

        // WHY: Report the captured native command snapshot in its recorded order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var commandIndex = 0; commandIndex < commands.Count; commandIndex++)
        {
            var command = commands[commandIndex];
            _output.WriteLine(command.Sql);
            _output.WriteLine(JsonSerializer.Serialize(command.Parameters));
        }

        // Assert
        Assert.True(exists);
        Assert.Contains(database.ServerFacts.ReadOnlyMode, s_expectedString0Off);
        Assert.Contains(commands, command => command.Sql.Contains("NativeNodes", StringComparison.Ordinal));
        var qualification = Assert.Single(
            commands,
            command =>
                command.Sql.Contains("information_schema.TABLES", StringComparison.Ordinal));

        Assert.Equal(
            s_expectedStringNativeEdgesNativeGraphsNativeNodes,
            qualification
                .Parameters
                .Where(parameter => parameter.Name.StartsWith("@t", StringComparison.Ordinal))
                .Select(parameter => Assert.IsType<string>(parameter.Value))
                .Order(StringComparer.Ordinal));

        Assert.All(commands, command => Assert.Equal(0, command.OpenReadersAtStart));
        Assert.Equal(0, openReaders);
        Assert.Equal(0, constructions);
        Assert.Equal(0, materializations);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(
            ConnectionState.Open,
            context.Database.GetDbConnection()
                .State);

        Assert.Same(transaction, context.Database.CurrentTransaction);
    }
}
