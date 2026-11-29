namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed class MappingContext : DbContext
{
    public MappingContext(
        DbContextOptions<MappingContext> options
    ) : base(options) { }

    public Action<ModelBuilder>? Configuration { get; init; }
    public Action<ModelConfigurationBuilder>? ConventionConfiguration { get; init; }
    public bool IncludeHostFilters { get; init; }
    public long TenantId { get; set; }

    protected override void ConfigureConventions(
        ModelConfigurationBuilder configurationBuilder
    )
    {
        configurationBuilder
            .Properties<FamilyId>()
            .HaveConversion<FamilyIdConverter>();

        configurationBuilder
            .Properties<PersonId>()
            .HaveConversion<PersonIdConverter>();

        configurationBuilder
            .Properties<MembershipId>()
            .HaveConversion<MembershipIdConverter>();

        configurationBuilder
            .Properties<TimeSpan>()
            .HaveConversion<DurationTicksConverter>();

        configurationBuilder
            .Properties<DateTime>()
            .HaveConversion<UtcDateTimeConverter>()
            .HaveColumnType("datetime(6)");

        ConventionConfiguration?.Invoke(configurationBuilder);
    }

    protected override void OnModelCreating(
        ModelBuilder modelBuilder
    )
    {
        (Configuration ?? MappingDefinitions.ConfigureAll)(modelBuilder);

        if (IncludeHostFilters)
        {
            modelBuilder
                .Entity<BasicNode>()
                .HasQueryFilter(row => row.TenantId == TenantId);
        }
    }
}

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class MappingModelCacheKeyFactory : IModelCacheKeyFactory
{
    public object Create(
        DbContext context,
        bool designTime
    ) => context is MappingContext mapping
        ? (context.GetType(), mapping.Configuration, mapping.ConventionConfiguration, mapping.IncludeHostFilters,
            designTime)
        : (context.GetType(), designTime);
}

internal sealed class MappingFinalizingProbe
    : IModelFinalizingConvention
{
    private readonly Action<IConventionModel> _inspect;

    internal MappingFinalizingProbe(
        Action<IConventionModel> inspect
    )
    {
        _inspect = inspect;
    }

    public void ProcessModelFinalizing(
        IConventionModelBuilder modelBuilder,
        IConventionContext<
            IConventionModelBuilder> context
    ) => _inspect(modelBuilder.Metadata);
}

public sealed class OfflineConnectionGuard : DbConnectionInterceptor
{
    public int OpenAttempts { get; private set; }

    public override InterceptionResult ConnectionOpening(
        DbConnection connection,
        ConnectionEventData eventData,
        InterceptionResult result
    )
    {
        OpenAttempts++;
        throw new InvalidOperationException("An offline graph acceptance test attempted a database connection.");
    }

    public override ValueTask<InterceptionResult> ConnectionOpeningAsync(
        DbConnection connection,
        ConnectionEventData eventData,
        InterceptionResult result,
        CancellationToken cancellationToken = default
    )
    {
        OpenAttempts++;
        throw new InvalidOperationException("An offline graph acceptance test attempted a database connection.");
    }
}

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
