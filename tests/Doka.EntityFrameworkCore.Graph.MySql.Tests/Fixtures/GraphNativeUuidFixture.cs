namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Qualifies the actual provider's unsupported native UUID mapping before any database access.</summary>
internal static class GraphNativeUuidFixture
{
    /// <summary>Requires a model failure while the exact provider connection remains unopened.</summary>
    internal static void AssertUnsupported(
        MariaDbTarget target,
        Action<ModelBuilder> configure
    )
    {
        using var connection = new MySqlConnection(
            "Server=127.0.0.1;Database=uuid_model_only;User ID=unused;GuidFormat=Binary16");

        var options = new DbContextOptionsBuilder<NativeContext>();
        options
            .UseMySql(connection, target.NativeVersion, provider => provider.UseGraphs())
            .ReplaceService<IModelCacheKeyFactory, NativeModelCacheKeyFactory>();

        using var context = new NativeContext(options.Options)
        {
            Configuration = configure,
            EngineVersion = target.ServerVersion,
        };

        // WHY: Record.Exception invokes this check synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => _ = context.Model);

        var unsupported = Assert.IsType<NotSupportedException>(failure);
        Assert.Contains("UUID", unsupported.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(ConnectionState.Closed, connection.State);
    }
}
