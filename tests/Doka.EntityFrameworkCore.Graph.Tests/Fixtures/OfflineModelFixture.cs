namespace Doka.EntityFrameworkCore.Graph.Tests;

internal sealed class OfflineModelFixture : IDisposable
{
    internal OfflineConnectionGuard Guard { get; } = new();

    public void Dispose() => Assert.Equal(0, Guard.OpenAttempts);

    internal MappingContext Create(
        Action<ModelBuilder>? configuration = null,
        bool hostFilters = false,
        Action<GraphOptionsBuilder>? graphOptions = null,
        IModel? model = null,
        Action<ModelConfigurationBuilder>? conventions = null
    )
    {
        var builder = new DbContextOptionsBuilder<MappingContext>();
        Configure(builder, Guard, graphOptions);

        if (model is not null)
        {
            builder.UseModel(model);
        }

        return new MappingContext(builder.Options)
        {
            Configuration = configuration,
            ConventionConfiguration = conventions,
            IncludeHostFilters = hostFilters,
        };
    }

    internal static void Configure(
        DbContextOptionsBuilder builder,
        OfflineConnectionGuard guard,
        Action<GraphOptionsBuilder>? graphOptions = null
    )
    {
        builder
            .UseMySql(
                "Server=127.0.0.1;Database=GraphAcceptance;UserID=offline;",
                MySqlServerVersion.MariaDb(new Version(11, 8, 0)),
                provider =>
                {
                    if (graphOptions is null)
                    {
                        provider.UseGraphs();
                    }
                    else
                    {
                        provider.UseGraphs(graphOptions);
                    }
                })
            .AddInterceptors(guard)
            .ReplaceService<IModelCacheKeyFactory, MappingModelCacheKeyFactory>();
    }

    internal static GraphModelDescriptor Descriptor<TGraph>(
        MappingContext context
    )
        where TGraph : GraphAccess, new()
    {
        _ = context.Graph<TGraph>();

        return GraphModelMapping.Get(context.Model, typeof(TGraph));
    }

    internal static GraphSourceDescriptor Source<TEntity>(
        GraphModelDescriptor descriptor,
        GraphSourceKind? kind = null
    ) => descriptor.Sources.Single(source => source.Metadata.ClrType == typeof(TEntity)
        && (kind is null || source.Kind == kind));
}
