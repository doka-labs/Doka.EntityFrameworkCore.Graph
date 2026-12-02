namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Builds real native models without allowing any network access in reference unit tests.</summary>
internal static class GraphReferenceTestContexts
{
    internal static NativeContext Create(
        string connectionString = "Server=127.0.0.1;Database=GraphReferences;UserID=offline;",
        Action<ModelBuilder>? configure = null
    )
    {
        var builder = new DbContextOptionsBuilder<NativeContext>();
        builder
            .UseMySql(
                connectionString,
                MySqlServerVersion.MariaDb(new Version(12, 3, 3)),
                native => native.UseGraphs())
            .ReplaceService<IModelCacheKeyFactory, NativeModelCacheKeyFactory>()
            .AddInterceptors(new ReferenceConnectionGuard());

        return new NativeContext(builder.Options)
        {
            Configuration = configure ?? NativeGraphDefinitions.ConfigureScalar,
            EngineVersion = new Version(12, 3, 3),
        };
    }

    internal sealed class ReferenceConnectionGuard : DbConnectionInterceptor
    {
        public override InterceptionResult ConnectionOpening(
            DbConnection connection,
            ConnectionEventData eventData,
            InterceptionResult result
        ) => throw new InvalidOperationException("Reference construction attempted IO.");

        public override ValueTask<InterceptionResult> ConnectionOpeningAsync(
            DbConnection connection,
            ConnectionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken = default
        ) => throw new InvalidOperationException("Reference construction attempted IO.");
    }
}
