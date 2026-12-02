namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Uses real EF entries/model/services and pure test-only native batching doubles.</summary>
internal sealed class HostProofTestFixture : IDisposable
{
    private readonly ServiceProvider _provider;

    internal HostProofTestFixture(
        bool selected = true,
        bool shadow = false,
        Action<ModelBuilder>? configure = null,
        Type? registrationType = null,
        Action<IServiceCollection>? alterServices = null
    )
    {
        var builder = NativeOptions();

        if (registrationType is not null)
        {
            var original = builder.Options.FindExtension<GraphOptionsExtension>()!;
            ((IDbContextOptionsBuilderInfrastructure)builder).AddOrUpdateExtension(
                new GraphOptionsExtension(
                    original.ProviderPolicyType,
                    original.QueryDefaults,
                    original.QueryLimits,
                    original.QueryExecutorType,
                    original.NativeConventionType,
                    original.ReferenceProviderType,
                    original.MutationExecutorType,
                    registrationType));
        }

        var services = new ServiceCollection();
        services.AddEntityFrameworkDokaMySql();

        for (var index = services.Count - 1; index >= 0; index--)
        {
            if (!services[index].IsKeyedService
                && (services[index].ServiceType == typeof(ICommandBatchPreparer)
                    || services[index].ServiceType == typeof(IBatchExecutor)))
            {
                services.RemoveAt(index);
            }
        }

        services.AddScoped<ICommandBatchPreparer, HostProofTestPreparer>();
        services.AddScoped<IBatchExecutor, HostProofTestExecutor>();
        ((IDbContextOptionsExtension)builder.Options.FindExtension<GraphOptionsExtension>()!).ApplyServices(services);
        alterServices?.Invoke(services);
        _provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        builder
            .UseInternalServiceProvider(_provider)
            .AddInterceptors(Guard);

        Context = new MappingContext(builder.Options)
        {
            Configuration = model =>
            {
                Configure(model, selected, shadow);
                configure?.Invoke(model);
            },
        };
    }

    internal MappingContext Context { get; }
    internal OfflineConnectionGuard Guard { get; } = new();
    internal IServiceProvider Services => ((IInfrastructure<IServiceProvider>)Context).Instance;
    internal GraphHostProofScopeState State => Context.GetService<GraphHostProofScopeState>();

    internal HostProofTestPreparer Preparer => (HostProofTestPreparer)GraphHostProofServiceRegistration
        .Original<ICommandBatchPreparer>(Services);

    internal HostProofTestExecutor Executor => (HostProofTestExecutor)GraphHostProofServiceRegistration
        .Original<IBatchExecutor>(Services);

    public void Dispose()
    {
        Context.Dispose();
        _provider.Dispose();
    }

    internal static DbContextOptionsBuilder<MappingContext> NativeOptions(
        DbContextOptionsBuilder<MappingContext>? builder = null
    )
    {
        builder ??= new DbContextOptionsBuilder<MappingContext>();
        builder.UseMySql(
            "Server=127.0.0.1;Database=Offline;UserID=offline;",
            MySqlServerVersion.MariaDb(new Version(12, 3, 3)),
            native => native.UseGraphs());

        return builder;
    }

    internal static void Configure(
        ModelBuilder model,
        bool selected,
        bool shadow
    )
    {
        MappingDefinitions.ConfigureBasic(model);

        if (shadow)
        {
            model
                .Entity<BasicNode>()
                .Property<long>("ShadowStorage")
                .ValueGeneratedOnAdd();

            model
                .Entity<BasicNode>()
                .HasKey("ShadowStorage");
        }

        if (selected)
        {
            model.HasGraph<BasicGraph>(graph => graph.Nodes<BasicNode>(source => source
                .PrivateProofs(proof => proof
                    .Version()
                    .ToTable("RpNodeProofs"))));
        }
    }

    internal (IList<IUpdateEntry> Entries, IUpdateAdapter Adapter, IUpdateEntry Node) AddNode()
    {
        Context.Add(
            new BasicNode
            {
                Id = 11,
                GraphId = Guid.Empty,
            });

        var adapter = Context
            .GetService<IUpdateAdapterFactory>()
            .Create();

        var node = adapter.Entries.Single(entry => entry.EntityType.ClrType == typeof(BasicNode));

        return (new List<IUpdateEntry> { node }, adapter, node);
    }

    internal GraphHostProofSaveAttempt Prepare(
        IReadOnlyList<IUpdateEntry> entries,
        IReadOnlyList<GraphHostProofOutputSlot>? outputs,
        long limit,
        HostProofTestOwner? owner,
        CancellationToken cancellationToken
    )
    {
        var model = Context.Model;
        var index = GraphModelMapping.GetHostProofIndex(model);
        var admissions = entries
            .Select(entry => new GraphHostProofEntryAdmission(
                entry,
                [entry.EntityState],
                index.Find(entry.EntityType)!
                    .Properties
                    .Select(item => item.Metadata)
                    .ToArray()))
            .ToArray();

        var selectedOutputs = outputs
            ?? entries
                .SelectMany(entry => index.Find(entry.EntityType)!
                    .GeneratedOutputs
                    .Where(item => entry.HasTemporaryValue(item.Metadata)
                        || entry.IsStoreGenerated(item.Metadata)
                        || entry.IsConceptualNull(item.Metadata))
                    .Select(item => new GraphHostProofOutputSlot(entry, item)))
                .ToArray();

        var plan = GraphHostProofSavePlan.Create(
            GraphContextRental.Capture(Context, model),
            index,
            admissions,
            selectedOutputs);

        var attempt = new GraphHostProofSaveAttempt(
            plan,
            owner ?? new HostProofTestOwner(),
            new GraphExecutionScope(new GraphQueryOptions { MaxRetainedSearchStates = limit }, cancellationToken));

        State.Install(attempt);

        return attempt;
    }
}
