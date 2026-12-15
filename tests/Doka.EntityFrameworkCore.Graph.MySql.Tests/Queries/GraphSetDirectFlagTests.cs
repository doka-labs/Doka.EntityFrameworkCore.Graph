namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Verifies native first-step flags across finite result roles and schema validation.</summary>
public sealed class GraphSetDirectFlagTests
{
    private readonly GraphDatabaseFixture _fixture;

    /// <summary>Initializes the service with the borrowed Host context.</summary>
    /// <param name="fixture">The selected native database fixture.</param>
    public GraphSetDirectFlagTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Gets native targets with both temporary and installed workset storage.</summary>
    public static TheoryData<string, bool> Targets => GraphSetQueryIntegrationTests.CacheTargets;

    /// <summary>Gets native targets for installed result schema validation.</summary>
    public static TheoryData<string> SelectedTargets => GraphDirectReadTests.SelectedTargets;

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Preserves native directness through self-pairs, repeated paths and origin aggregation.</summary>
    /// <param name="target">The native database target.</param>
    /// <param name="installed">Whether the query uses explicitly installed result roles.</param>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task ToListAsync_StoredDirectFlags_PreserveSelfEdgesAlternativePathsAndMultiOriginUnions(
        string target,
        bool installed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model =>
            {
                NativeGraphDefinitions.ConfigureScalar(model);

                if (installed)
                {
                    model.HasGraph<NativeDirectedGraph>(graph => graph.UseInstalledWorksets("StoredDirect"));
                }
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using (var seed = database.CreateContext())
        {
            seed.Add(new NativeGraphInstance { Id = 7 });

            for (long key = 1; key <= 5; key++)
            {
                seed.Add(
                    new NativeNode
                    {
                        GraphId = 7,
                        Id = key,
                        Enabled = true,
                    });
            }

            foreach (var (source, destination) in new[]
                {
                    (1L, 1L),
                    (1L, 2L),
                    (1L, 3L),
                    (2L, 3L),
                    (3L, 4L),
                })
            {
                seed.Add(
                    new NativeEdge
                    {
                        GraphId = 7,
                        FromId = source,
                        ToId = destination,
                        Enabled = true,
                    });
            }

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
        var pairs = await scope
            .ConnectionsFrom(node => node.Key == 1 || node.Key == 2 || node.Key == 5)
            .IncludingSelfPairs()
            .OrderBy(pair => pair.Source.Key)
            .ThenBy(pair => pair.Target.Key)
            .ToListAsync(cancellationToken);

        var union = await scope
            .ReachableFrom(new long[] { 1, 2, 5 })
            .IncludingAnchor()
            .SelectConnections()
            .OrderBy(connection => connection.Node.Key)
            .ToListAsync(cancellationToken);

        var reverse = await scope
            .ReachableTo(3)
            .IncludingAnchor()
            .SelectConnections()
            .OrderBy(connection => connection.Node.Key)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(
            new[]
            {
                (1L, 1L, true),
                (1L, 2L, true),
                (1L, 3L, true),
                (1L, 4L, false),
                (2L, 2L, false),
                (2L, 3L, true),
                (2L, 4L, false),
                (5L, 5L, false),
            },
            pairs.Select(pair => (pair.Source.Key, pair.Target.Key, pair.IsDirect)));

        Assert.Equal(
            new[]
            {
                (1L, true),
                (2L, true),
                (3L, true),
                (4L, false),
                (5L, false),
            },
            union.Select(connection => (connection.Node.Key, connection.IsDirect)));

        Assert.Equal(
            new[] { (1L, true), (2L, true), (3L, false) },
            reverse.Select(connection => (connection.Node.Key, connection.IsDirect)));

        Assert.Equal(
            union.Select(connection => (connection.Node.Key, connection.IsDirect)),
            pairs
                .GroupBy(pair => pair.Target.Key)
                .OrderBy(group => group.Key)
                .Select(group => (group.Key, group.Any(pair => pair.IsDirect))));

        Assert.Contains(
            database.Probe.Commands,
            command => command.Sql.StartsWith("UPDATE ", StringComparison.Ordinal)
                && command.Sql.Contains("`Direct` = 1", StringComparison.Ordinal));

        Assert.All(database.Probe.Commands, command => Assert.Equal(0, command.OpenReadersAtStart));
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    /// <summary>Rejects a nullable installed direct flag before any result-role write can occur.</summary>
    /// <param name="target">The native database target.</param>
    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task ToListAsync_InstalledDirectFlagSchemaDrift_RejectsBeforeResultRowsAreWritten(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model =>
            {
                NativeGraphDefinitions.ConfigureScalar(model);
                model.HasGraph<NativeDirectedGraph>(graph => graph.UseInstalledWorksets("DirectDrift"));
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await GraphDirectReadTests.SeedLiteralAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await context.Database.ExecuteSqlRawAsync(
            "ALTER TABLE `DirectDriftResultNext` MODIFY `Direct` int NULL",
            cancellationToken);

        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var scope = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural();

        using var observation = database.Probe.Observe();

        // Act
        var failure = await Assert.ThrowsAsync<GraphQueryException>(() => scope
            .ReachableFrom(1)
            .SelectConnections()
            .ToListAsync(cancellationToken));

        // Assert
        Assert.Equal(GraphQueryFailureReason.UnsupportedCombination, failure.Reason);
        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql.StartsWith("CREATE TEMPORARY TABLE", StringComparison.Ordinal));

        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql.StartsWith("INSERT INTO", StringComparison.Ordinal)
                && command.Sql.Contains("DirectDriftResult", StringComparison.Ordinal));

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }
}
