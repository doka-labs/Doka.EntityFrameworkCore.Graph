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
