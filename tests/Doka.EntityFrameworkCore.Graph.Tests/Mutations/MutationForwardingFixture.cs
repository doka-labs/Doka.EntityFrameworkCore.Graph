namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Provides actual EF bindings with one pure forwarding double, never native mutation proof.</summary>
internal sealed class MutationForwardingFixture : IDisposable
{
    private readonly ServiceProvider _services;

    internal MutationForwardingFixture(
        Action<ModelBuilder>? configure = null,
        Action<GraphOptionsBuilder>? graphOptions = null,
        bool registerExecutor = true,
        Action<IServiceCollection>? configureServices = null
    )
    {
        var builder = new DbContextOptionsBuilder<MappingContext>();
        builder.UseMySql(
            "Server=127.0.0.1;Database=GraphAcceptance;UserID=offline;",
            MySqlServerVersion.MariaDb(new Version(12, 3, 3)),
            native =>
            {
                if (graphOptions is null)
                {
                    native.UseGraphs();
                }
                else
                {
                    native.UseGraphs(graphOptions);
                }
            });

        var original = builder.Options.FindExtension<GraphOptionsExtension>()!;
        var selected = new GraphOptionsExtension(
            original.ProviderPolicyType,
            original.QueryDefaults,
            original.QueryLimits,
            original.QueryExecutorType,
            original.NativeConventionType,
            original.ReferenceProviderType,
            typeof(MutationForwardingExecutor));

        ((IDbContextOptionsBuilderInfrastructure)builder).AddOrUpdateExtension(selected);
        var services = new ServiceCollection();
        services.AddEntityFrameworkDokaMySql();
        ((IDbContextOptionsExtension)selected).ApplyServices(services);

        if (!registerExecutor)
        {
            for (var index = services.Count - 1; index >= 0; index--)
            {
                if (!services[index].IsKeyedService
                    && services[index].ServiceType == typeof(GraphMutationExecutor))
                {
                    services.RemoveAt(index);
                }
            }
        }

        configureServices?.Invoke(services);
        _services = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        builder
            .UseInternalServiceProvider(_services)
            .AddInterceptors(Guard);

        Context = new MappingContext(builder.Options)
        {
            Configuration = configure ?? MappingDefinitions.ConfigureBasic,
        };

        // WHY: Configure the exact real EF-scoped double used by forwarding, never a separately created
        // object or a factory that hides its descriptor. Ambiguous scopes remain visible to negative tests.
        Executors = Context
            .GetService<IEnumerable<GraphMutationExecutor>>()
            .ToArray();
    }

    internal static GraphData<string?> Note { get; } = new("note");
    internal static GraphData<MutationProbeValues> Probe { get; } = new("probe");

    internal MappingContext Context { get; }
    internal OfflineConnectionGuard Guard { get; } = new();
    internal IReadOnlyList<GraphMutationExecutor> Executors { get; }

    internal MutationForwardingExecutor Executor => Executors is [MutationForwardingExecutor executor]
        ? executor
        : throw new InvalidOperationException("The fixture does not have exactly one forwarding executor.");

    public void Dispose()
    {
        Context.Dispose();
        _services.Dispose();
        Assert.Equal(0, Guard.OpenAttempts);
    }

    internal static void ConfigureData(
        ModelBuilder model
    )
    {
        MappingDefinitions.ConfigureBasic(model);
        model.HasGraph<BasicGraph>(graph => graph.Edges<BasicEdge>(edge => edge
            .HasData(Note, data => data.Value(row => row.Note))
            .HasData(Probe, data => data.Map(value => value.Note, row => row.Note))));
    }
}
