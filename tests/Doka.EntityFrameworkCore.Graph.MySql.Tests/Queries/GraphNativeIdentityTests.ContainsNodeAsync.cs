namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeIdentityTests
{
    [Theory]
    [MemberData(nameof(ConvertedRepresentations))]
    public async Task ContainsNodeAsync_ConvertedKeys_UseNativeCaseAndAccentEqualityAndReturnStoredRepresentatives(
        string target,
        string requestedSource
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            NativeGraphDefinitions.ConfigureConverted,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using (var seed = database.CreateContext())
        {
            seed.Add(new NativeGraphInstance { Id = 7 });
            seed.AddRange(
                new NativeConvertedNode
                {
                    GraphId = 7,
                    Id = new NativeCode("Caf\u00e9"),
                },
                new NativeConvertedNode
                {
                    GraphId = 7,
                    Id = new NativeCode("Fin"),
                });

            seed.Add(
                new NativeConvertedEdge
                {
                    GraphId = 7,
                    From = new NativeCode("Caf\u00e9"),
                    To = new NativeCode("Fin"),
                });

            await seed.SaveChangesAsync(cancellationToken);
        }

        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var scope = context
            .Graph<NativeConvertedGraph>()
            .InGraph(7)
            .Structural();

        using var observation = database.Probe.Observe();

        // Act
        var exists = await scope.ContainsNodeAsync(new NativeCode(requestedSource), cancellationToken);
        var result = await scope
            .PathsBetween(new NativeCode(requestedSource), new NativeCode("FIN"))
            .ShortestAsync(cancellationToken);

        // Assert
        Assert.True(exists);
        Assert.Equal(GraphPathOutcome.Found, result.Outcome);
        var path = Assert.IsType<GraphPath<long, NativeCode, SimpleEdgeKey<NativeCode>>>(result.Path);
        var step = Assert.Single(path);
        Assert.Equal(new NativeCode("Caf\u00e9"), path.Start.Key);
        Assert.Equal(new NativeCode("Fin"), path.End.Key);
        Assert.Equal(
            new SimpleEdgeKey<NativeCode>(
                new NativeCode("Caf\u00e9"),
                new NativeCode("Fin"),
                EdgeKind.Directed),
            step.Edge.Key);

        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ContainsNodeAsync_NamedSharedRoot_SelectsOnlyTheDeclaredPopulationForExistenceAndEdges(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            NativeGraphDefinitions.ConfigureShared,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using (var seed = database.CreateContext())
        {
            seed.Add(new NativeGraphInstance { Id = 7 });
            seed
                .Set<NativeNode>("SelectedNodes")
                .AddRange(
                    new NativeNode
                    {
                        GraphId = 7,
                        Id = 11,
                    },
                    new NativeNode
                    {
                        GraphId = 7,
                        Id = 22,
                    });

            seed
                .Set<NativeNode>("UnselectedNodes")
                .AddRange(
                    new NativeNode
                    {
                        GraphId = 7,
                        Id = 11,
                    },
                    new NativeNode
                    {
                        GraphId = 7,
                        Id = 33,
                    });

            seed.Add(
                new NativeEdge
                {
                    GraphId = 7,
                    FromId = 11,
                    ToId = 22,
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
        var excluded = await scope.ContainsNodeAsync(33, cancellationToken);
        var route = await scope
            .PathsBetween(11, 22)
            .ShortestAsync(cancellationToken);

        // Assert
        Assert.False(excluded);
        Assert.Equal(GraphPathOutcome.Found, route.Outcome);
        var path = Assert.IsType<GraphPath<long, long, SimpleEdgeKey<long>>>(route.Path);
        Assert.Single(path);
        Assert.Equal(11, path.Start.Key);
        Assert.Equal(22, path.End.Key);
        Assert.DoesNotContain(
            database.Probe.Commands,
            command =>
                command.Sql.Contains("`UnselectedNodes`", StringComparison.Ordinal));

        Assert.Contains(
            database.Probe.Commands,
            command => command.Sql.Contains(
                "`SelectedNodes`",
                StringComparison.Ordinal));

        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ContainsNodeAsync_DistinctSharedOriginalsClaimingOneIdentity_FailInsteadOfReturningABoolean(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            NativeGraphDefinitions.ConfigureSharedBoth,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using (var seed = database.CreateContext())
        {
            seed.Add(new NativeGraphInstance { Id = 7 });
            seed
                .Set<NativeNode>("SelectedNodes")
                .Add(
                    new NativeNode
                    {
                        GraphId = 7,
                        Id = 11,
                    });

            seed
                .Set<NativeNode>("UnselectedNodes")
                .Add(
                    new NativeNode
                    {
                        GraphId = 7,
                        Id = 11,
                    });

            await seed.SaveChangesAsync(cancellationToken);
        }

        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        using var observation = database.Probe.Observe();

        // Act
        var error = await Record.ExceptionAsync(() => context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .ContainsNodeAsync(11, cancellationToken));

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.SourceIdentityConflict,
            Assert.IsType<GraphQueryException>(error)
                .Reason);

        Assert.Contains(
            database.Probe.Commands,
            command => command.Sql.Contains(
                "`SelectedNodes`",
                StringComparison.Ordinal));

        Assert.Contains(
            database.Probe.Commands,
            command => command.Sql.Contains(
                "`UnselectedNodes`",
                StringComparison.Ordinal));

        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
