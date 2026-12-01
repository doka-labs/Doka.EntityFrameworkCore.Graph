namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphPairGuardConcurrencyTests
{
    [Fact]
    public void
        GraphPairGuardConcurrency_ANavigationEndpoint_CannotSelectOneOfTwoSameMetadataNodePopulationsImplicitly()
    {
        // Arrange
        var guard = new GuardOfflineConnection();
        var options = new DbContextOptionsBuilder<NativeContext>()
            .UseMySql(
                "Server=127.0.0.1;Database=GuardAliasOffline;UserID=offline;",
                MySqlServerVersion.MariaDb(new Version(12, 3, 3)),
                native => native.UseGraphs())
            .ReplaceService<IModelCacheKeyFactory, NativeModelCacheKeyFactory>()
            .AddInterceptors(guard)
            .Options;

        using var context = new NativeContext(options)
        {
            Configuration = model => Configure(
                model,
                "none",
                named: false,
                fixedInstance: false,
                nested: false,
                joined: true,
                family: "same",
                ambiguousNode: true),
            EngineVersion = new Version(12, 3, 3),
        };

        // Act
        // WHY: Record.Exception invokes this check synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => _ = context.Model);

        // Assert
        Assert.Equal(
            GraphMappingFailureReason.EndpointIdentityMismatch,
            Assert.IsType<GraphMappingException>(failure)
                .Reason);

        Assert.Contains("one declared node population", failure.Message, StringComparison.Ordinal);

        // WHY: The interceptor independently records native opening attempts. Resolving Database
        // services here would initialize the intentionally rejected model a second time outside Act.
        Assert.Equal(0, guard.OpeningAttempts);
    }
}
