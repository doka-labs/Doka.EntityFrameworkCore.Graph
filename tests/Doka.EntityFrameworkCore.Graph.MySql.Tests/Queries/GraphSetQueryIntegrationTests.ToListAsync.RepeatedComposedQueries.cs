namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphSetQueryIntegrationTests
{
    [Theory]
    [MemberData(nameof(CacheTargets))]
    public async Task ToListAsync_RepeatedComposedQueries_ReuseCompilationWithoutAliasingSimultaneousProducers(
        string target,
        bool installed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var configure = CacheModel(installed);
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await GraphDirectReadTests.SeedLiteralAsync(database, cancellationToken);
        await using var context = CacheContext(database, configure);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var query = CacheQuery(context);
        using var observation = database.Probe.Observe();

        // Act
        var first = await query.ToListAsync(cancellationToken);
        var compiledFirst = database.Probe.QueryCompilations;
        var firstCommands = database.Probe.Commands;
        using var repeatedObservation = database.Probe.Observe();
        var repeated = await query.ToListAsync(cancellationToken);
        var secondCommands = database.Probe.Commands;

        // Assert
        Assert.Equal(new long[] { 2, 3, 4, 5 }, first);
        Assert.Equal(first, repeated);
        Assert.True(compiledFirst > 0);
        Assert.Equal(0, database.Probe.QueryCompilations);
        Assert.Equal(
            firstCommands
                .Where(command => command.Sql.Contains(GraphQueryRelation.NativeOutputTag, StringComparison.Ordinal))
                .Select(command => command.Sql),
            secondCommands
                .Where(command => command.Sql.Contains(GraphQueryRelation.NativeOutputTag, StringComparison.Ordinal))
                .Select(command => command.Sql));

        if (!installed)
        {
            var firstTables = firstCommands
                .Where(command => command.Sql.StartsWith("CREATE TEMPORARY TABLE", StringComparison.Ordinal))
                .Select(command => command.Sql)
                .ToArray();

            Assert.Equal(6, firstTables.Length);
            Assert.Equal(
                6,
                firstTables
                    .Distinct(StringComparer.Ordinal)
                    .Count());

            Assert.Equal(
                firstTables,
                secondCommands
                    .Where(command => command.Sql.StartsWith("CREATE TEMPORARY TABLE", StringComparison.Ordinal))
                    .Select(command => command.Sql));
        }

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task ToListAsync_MultiOrigin_SeekKeepsRepeatedPhysicalEdgesAcrossBoundedFrontierPages(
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

            for (long id = 1; id <= 143; id++)
            {
                seed.Add(
                    new NativeNode
                    {
                        GraphId = 7,
                        Id = id,
                        Enabled = true,
                    });
            }

            for (long id = 1; id <= 140; id++)
            {
                seed.Add(
                    new NativeEdge
                    {
                        GraphId = 7,
                        FromId = id,
                        ToId = 141,
                        Enabled = true,
                    });
            }

            seed.Add(
                new NativeEdge
                {
                    GraphId = 7,
                    FromId = 141,
                    ToId = 142,
                    Enabled = true,
                });

            seed.Add(
                new NativeEdge
                {
                    GraphId = 7,
                    FromId = 142,
                    ToId = 143,
                    Enabled = true,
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
        var pairs = await scope
            .ConnectionsFrom(node => node.Key <= 140)
            .OrderBy(pair => pair.Source.Key)
            .ThenBy(pair => pair.Target.Key)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(420, pairs.Count);
        Assert.Equal(140, pairs.Count(pair => pair.IsDirect));
        Assert.Equal(
            140,
            pairs
                .Select(pair => pair.Source.Key)
                .Distinct()
                .Count());

        Assert.All(
            pairs.GroupBy(pair => pair.Source.Key),
            origin => Assert.Equal(new long[] { 141, 142, 143 }, origin.Select(pair => pair.Target.Key)));

        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql.Contains("OFFSET", StringComparison.OrdinalIgnoreCase));

        Assert.All(database.Probe.Commands, command => Assert.Equal(0, command.OpenReadersAtStart));
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task ToListAsync_NativePopulation_ComposesFilterProjectionAndExactCount(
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

        var scope = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural();

        using var observation = database.Probe.Observe();

        // Act
        var values = await scope
            .Nodes
            .Where(node => node.Key >= 4)
            .Select(node => node.Key)
            .OrderByDescending(key => key)
            .ToListAsync(cancellationToken);

        var count = await scope
            .Nodes
            .Where(node => node.Key >= 4)
            .LongCountAsync(cancellationToken);

        var edges = await scope
            .Edges
            .Where(edge => edge.Source == 1)
            .Select(edge => edge.Target)
            .OrderBy(key => key)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(new long[] { 6, 5, 4 }, values);
        Assert.Equal(3, count);
        Assert.Equal(new long[] { 2, 3 }, edges);
        Assert.Contains(database.Probe.Commands, command => command.Sql.Contains("COUNT(*)", StringComparison.Ordinal));
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task ToListAsync_MultiAnchorFrontier_PreservesOriginPairsAndNativeDirectFlags(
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

        var scope = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural();

        // Act
        var reached = await scope
            .ReachableFrom(new long[] { 1, 3, 1 })
            .Select(node => node.Key)
            .OrderBy(key => key)
            .ToListAsync(cancellationToken);

        var pairs = await scope
            .ConnectionsFrom(node => node.Key == 1 || node.Key == 3)
            .OrderBy(pair => pair.Source.Key)
            .ThenBy(pair => pair.Target.Key)
            .ToListAsync(cancellationToken);

        var direct = await scope
            .ReachableFrom(1)
            .SelectConnections()
            .OrderBy(connection => connection.Node.Key)
            .ToListAsync(cancellationToken);

        var combined = await scope
            .ReachableFrom(new long[] { 1, 3, 1 })
            .SelectConnections()
            .OrderBy(connection => connection.Node.Key)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(new long[] { 2, 3, 4, 5 }, reached);
        Assert.Equal(
            new[]
            {
                (1L, 2L),
                (1L, 3L),
                (1L, 4L),
                (1L, 5L),
                (3L, 4L),
                (3L, 5L),
            },
            pairs.Select(pair => (pair.Source.Key, pair.Target.Key)));

        Assert.Equal(s_expectedBoolTrueTrueFalseFalse, direct.Select(connection => connection.IsDirect));
        Assert.Equal(new long[] { 2, 3, 4, 5 }, combined.Select(connection => connection.Node.Key));
        Assert.Equal(s_expectedBoolTrueTrueFalseTrue, combined.Select(connection => connection.IsDirect));
        Assert.Equal(
            combined.Select(connection => (connection.Node.Key, connection.IsDirect)),
            pairs
                .GroupBy(pair => pair.Target.Key)
                .OrderBy(group => group.Key)
                .Select(group => (group.Key, group.Any(pair => pair.IsDirect))));

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }
}
