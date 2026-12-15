namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Checks complete native frontier seeking across physical-key and anchor-order boundaries.</summary>
public sealed class GraphFrontierSeekRegressionTests
{
    private readonly GraphDatabaseFixture _fixture;

    public GraphFrontierSeekRegressionTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Gets exact and one-transition-short proofs for every selected native engine.</summary>
    public static TheoryData<string, long> Limits
    {
        get
        {
            var data = new TheoryData<string, long>();
            var selected = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < selected.Count; index++)
            {
                data.Add(selected[index].Alias, 260);
                data.Add(selected[index].Alias, 259);
            }

            return data;
        }
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    [Theory]
    [MemberData(nameof(Limits))]
    public async Task ExploreAsync_TemporaryFrontier_SeekKeepsLowerPhysicalKeysAtALaterAnchorWithoutDoubleCharging(
        string target,
        long limit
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
                    StorageId = 1,
                    GraphId = 7,
                    Id = 1,
                });

            seed.Add(
                new NativeNode
                {
                    StorageId = 2,
                    GraphId = 7,
                    Id = 2,
                });

            seed.Add(
                new NativeNode
                {
                    StorageId = 3,
                    GraphId = 7,
                    Id = 3,
                });

            seed.Add(
                new NativeNode
                {
                    StorageId = 9999,
                    GraphId = 7,
                    Id = 9999,
                });

            seed.Add(
                new NativeEdge
                {
                    StorageId = 1001,
                    GraphId = 7,
                    FromId = 1,
                    ToId = 2,
                });

            seed.Add(
                new NativeEdge
                {
                    StorageId = 1002,
                    GraphId = 7,
                    FromId = 1,
                    ToId = 3,
                });

            for (var index = 0; index < 129; index++)
            {
                var first = 10000L + index;
                var second = 20000L + index;
                seed.Add(
                    new NativeNode
                    {
                        StorageId = first,
                        GraphId = 7,
                        Id = first,
                    });

                seed.Add(
                    new NativeNode
                    {
                        StorageId = second,
                        GraphId = 7,
                        Id = second,
                    });

                seed.Add(
                    new NativeEdge
                    {
                        StorageId = 5000 + index,
                        GraphId = 7,
                        FromId = 2,
                        ToId = first,
                    });

                // WHY: The later anchor deliberately has smaller physical locators. Seeking
                // by locator alone would lose its complete branch after the first bounded page.
                seed.Add(
                    new NativeEdge
                    {
                        StorageId = 100 + index,
                        GraphId = 7,
                        FromId = 3,
                        ToId = second,
                    });
            }

            await seed.SaveChangesAsync(cancellationToken);
        }

        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var query = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .WithQueryOptions(new GraphQueryOptions { MaxExaminedTransitions = limit })
            .ReachabilityBetween(1, 9999);

        using var observation = database.Probe.Observe();

        // Act
        var result = await query.ExploreAsync(cancellationToken);

        // Assert
        Assert.Equal(limit == 260, result.IsComplete);
        Assert.Equal(
            limit == 260
                ? false
                : null,
            result.IsReachable);

        Assert.Equal(
            limit == 260
                ? GraphStopReason.Completed
                : GraphStopReason.TransitionLimit,
            result.StopReason);

        Assert.Contains(
            database.Probe.Commands,
            command => command.Sql.Contains("CREATE TEMPORARY TABLE", StringComparison.OrdinalIgnoreCase));

        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql.Contains("OFFSET", StringComparison.OrdinalIgnoreCase));

        Assert.All(database.Probe.Commands, command => Assert.Equal(0, command.OpenReadersAtStart));
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }
}
