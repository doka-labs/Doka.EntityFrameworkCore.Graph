namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphPagingIntegrationTests
{
    /// <summary>
    /// Retains real before/after Graph registration timing without duplicating equivalent DI containers.
    /// </summary>
    /// <param name="target">The actual retained native server profile.</param>
    /// <param name="specific">Whether the Host replaces one specific native implementation.</param>
    [Theory]
    [MemberData(nameof(EquivalentReplacementCases))]
    public async Task GetService_EquivalentHostReplacementTimings_ShareSingletonsAndKeepDistinctScopes(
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

        await using var before = new NativeContext(
            ReplacementOptions(
                database,
                specific
                    ? 3
                    : 1))
        {
            EngineVersion = database.Target.ServerVersion,
        };

        await using var after = new NativeContext(
            ReplacementOptions(
                database,
                specific
                    ? 4
                    : 2))
        {
            EngineVersion = database.Target.ServerVersion,
        };

        database.TrackContext(before);
        database.TrackContext(after);
        using var observation = database.Probe.Observe();

        // Act
        var firstSingleton = before.GetService<IModelSource>();
        var secondSingleton = after.GetService<IModelSource>();
        var firstFactory = before
            .GetService<IQueryTranslationPostprocessorFactory>();

        var secondFactory = after
            .GetService<IQueryTranslationPostprocessorFactory>();

        var firstSql = before
            .Set<NativeNode>()
            .Take(1)
            .ToQueryString();

        var secondSql = after
            .Set<NativeNode>()
            .Take(1)
            .ToQueryString();

        // Assert
        Assert.Same(firstSingleton, secondSingleton);

        // WHY: EF builds one model per model cache key; the instance can still differ because EF skips storing a
        // model in its size-limited memory cache when the cache is full, so the key states the shared model.
        Assert.Equal(
            before
                .GetService<IModelCacheKeyFactory>()
                .Create(before, designTime: false),
            after
                .GetService<IModelCacheKeyFactory>()
                .Create(after, designTime: false));

        Assert.NotSame(firstFactory, secondFactory);
        Assert.Contains("host-factory-witness", firstSql, StringComparison.Ordinal);
        Assert.Contains("host-factory-witness", secondSql, StringComparison.Ordinal);
        Assert.Empty(database.Probe.Commands);
        Assert.Equal(
            ConnectionState.Closed,
            before.Database.GetDbConnection()
                .State);

        Assert.Equal(
            ConnectionState.Closed,
            after.Database.GetDbConnection()
                .State);
    }
}
