namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphSetQueryIntegrationTests
{
    /// <summary>Recompiles an explicitly evicted query without losing native result or workspace ownership.</summary>
    /// <param name="target">The actual retained native server profile.</param>
    /// <param name="installed">Whether the result uses explicitly installed workspace tables.</param>
    [Theory]
    [MemberData(nameof(CacheTargets))]
    public async Task Observe_EvictedCompilation_PreservesResultsAndReleasesActualWorkspaceOwnership(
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
        var first = await query.ToListAsync(cancellationToken);
        var cache = (MemoryCache)context
            .GetService<IMemoryCache>();

        // Act
        using var observation = database.Probe.Observe();
        cache.Compact(1.0);
        var repeated = await query.ToListAsync(cancellationToken);
        var compilations = database.Probe.QueryCompilations;
        var remainingRows = 0L;

        if (installed)
        {
            var definition = GraphModelMapping.Get(context.Model, typeof(NativeDirectedGraph));
            var roles = definition.Workset.InstalledResultStorageEntities.ToArray();

            // WHY: Complete each installed result count before adding it to the shared remaining-row total.
            // ReSharper disable once LoopCanBeConvertedToQuery
            foreach (var roleValue in roles)
            {
                remainingRows += await context
                    .Set<Dictionary<string, object>>(roleValue.Name)
                    .LongCountAsync(cancellationToken);
            }
        }

        // Assert
        Assert.Equal(new long[] { 2, 3, 4, 5 }, first);
        Assert.Equal(first, repeated);
        Assert.True(compilations > 0);
        Assert.Equal(0, remainingRows);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    /// <summary>Shares compiler services while attributing callbacks only to the observed database.</summary>
    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task Observe_SharedCompilationObserver_IgnoresAForeignRegisteredContext(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var first = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var second = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = first.CreateContext();
        await using var foreign = second.CreateContext();
        var prefix = "compilation-owner-"
            + Guid
                .NewGuid()
                .ToString("N");

        var firstServices = context.GetService<IModelSource>();
        var secondServices = foreign.GetService<IModelSource>();

        // Act
        using var firstObservation = first.Probe.Observe();
        var foreignSql = foreign
            .Set<NativeNode>()
            .TagWith(prefix + "-foreign")
            .ToQueryString();

        var afterForeign = first.Probe.QueryCompilations;
        var firstSql = context
            .Set<NativeNode>()
            .TagWith(prefix + "-first")
            .ToQueryString();

        var afterFirst = first.Probe.QueryCompilations;
        using var secondObservation = second.Probe.Observe();
        var secondSql = foreign
            .Set<NativeNode>()
            .TagWith(prefix + "-second")
            .ToQueryString();

        var afterSecond = second.Probe.QueryCompilations;

        // Assert
        Assert.Same(firstServices, secondServices);
        Assert.Equal(0, afterForeign);
        Assert.Equal(1, afterFirst);
        Assert.Equal(1, afterSecond);
        Assert.Equal(1, first.Probe.QueryCompilations);
        Assert.Contains(prefix + "-foreign", foreignSql, StringComparison.Ordinal);
        Assert.Contains(prefix + "-first", firstSql, StringComparison.Ordinal);
        Assert.Contains(prefix + "-second", secondSql, StringComparison.Ordinal);
        Assert.Empty(first.Probe.Commands);
        Assert.Empty(second.Probe.Commands);
        Assert.Equal(
            ConnectionState.Closed,
            context.Database.GetDbConnection()
                .State);

        Assert.Equal(
            ConnectionState.Closed,
            foreign.Database.GetDbConnection()
                .State);
    }
}
