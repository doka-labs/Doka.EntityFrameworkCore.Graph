namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Selects native reader postprocessing while sharing the preserving Graph compiler registration.</summary>
internal static class MySqlGraphPagingServices
{
    internal static void Install(
        IServiceCollection services
    )
    {
        InstallNative(services);
        GraphRelationalPagingServices.Install(
            services,
            typeof(MySqlDbContextOptionsBuilder).Assembly,
            typeof(MySqlGraphPagingCompilationContextFactory),
            static (provider, inner) => new MySqlGraphPagingPostprocessorFactory(provider, inner));
    }

    internal static void InstallNative(
        IServiceCollection services
    ) => services.TryAddEnumerable(
        ServiceDescriptor.Scoped<IMethodCallTranslatorPlugin, MySqlGraphPagingComparisonPlugin>());
}
