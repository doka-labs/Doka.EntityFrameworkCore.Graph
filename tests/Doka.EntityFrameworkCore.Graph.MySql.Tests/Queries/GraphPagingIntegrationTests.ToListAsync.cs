namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphPagingIntegrationTests
{
    [Theory]
    [MemberData(nameof(OpaqueCompilationCases))]
    public async Task ToListAsync_OpaqueCompilationFactory_PreservesHostQueriesAndRejectsGraphBeforeIo(
        string target,
        bool specific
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
        var options = new DbContextOptionsBuilder<NativeContext>();
        database.ConfigureAutomaticOptions(options, false, true);
        options.EnableServiceProviderCaching(false);

        if (specific)
        {
            var replace = typeof(DbContextOptionsBuilder)
                .GetMethods()
                .Single(method =>
                    method.Name == nameof(DbContextOptionsBuilder.ReplaceService)
                    && method.GetGenericArguments()
                        .Length
                    == 3);

            replace
                .MakeGenericMethod(
                    typeof(IQueryCompilationContextFactory),
                    NativeCompilationFactoryType,
                    typeof(OpaqueCompilationFactory))
                .Invoke(options, []);
        }
        else
        {
            options.ReplaceService<IQueryCompilationContextFactory,
                OpaqueCompilationFactory>();
        }

        await using var context = new NativeContext(options.Options) { EngineVersion = database.Target.ServerVersion };
        database.TrackContext(context);
        var query = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .Nodes
            .Select(node => node.Key);

        // Act
        var host = await context
            .Set<NativeNode>()
            .Where(row => row.GraphId == 7)
            .OrderBy(row => row.Id)
            .Select(row => row.Id)
            .ToListAsync(cancellationToken);

        var hostCommands = database.Probe.Commands;
        using var observation = database.Probe.Observe();
        var failure =
            await Record.ExceptionAsync(() => query.ToPageAsync(new GraphPageRequest.Offset(0, 2), cancellationToken));

        // Assert
        Assert.Equal(
            new long[]
            {
                1,
                2,
                3,
                4,
                5,
                6,
            },
            host);

        Assert.Contains(
            hostCommands,
            command => command.Sql.Contains(
                "host-opaque-compilation-witness",
                StringComparison.Ordinal));

        Assert.Equal(
            GraphQueryFailureReason.UnsupportedCombination,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.Empty(database.Probe.Commands);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(
            ConnectionState.Closed,
            context.Database.GetDbConnection()
                .State);
    }
}
