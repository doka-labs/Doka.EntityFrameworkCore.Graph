namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Supplies fresh tenant parameters while reusing the actual configured host model.</summary>
public sealed class NativeContext : DbContext
{
    /// <summary>Creates a host context with its existing native provider options.</summary>
    /// <param name="options">The options belonging to this host database.</param>
    public NativeContext(
        DbContextOptions<NativeContext> options
    ) : base(options) { }

    internal Action<ModelBuilder> Configuration { get; init; } = NativeGraphDefinitions.ConfigureScalar;
    internal bool UseHostFilters { get; init; }
    internal bool UseAccessRuleFilter { get; init; }
    internal Version EngineVersion { get; init; } = new(10, 11, 19);

    /// <summary>Gets or sets the current host tenant used by native EF global filters.</summary>
    public long TenantId { get; set; }

    /// <summary>Gets or sets the current flag consumed by the second named host filter.</summary>
    public bool IncludeDisabled { get; set; }

    /// <summary>Gets the actual DbSet property consumed inside the correlated host filter.</summary>
    public DbSet<NativeAccessRule> AccessRules => Set<NativeAccessRule>();

    /// <inheritdoc />
    protected override void OnModelCreating(
        ModelBuilder modelBuilder
    )
    {
        if (!UseAccessRuleFilter)
        {
            modelBuilder.Ignore<NativeAccessRule>();
        }

        Configuration(modelBuilder);

        if (UseHostFilters)
        {
            modelBuilder
                .Entity<NativeNode>()
                .HasQueryFilter("HostTenant", row => row.TenantId == TenantId);

            modelBuilder
                .Entity<NativeNode>()
                .HasQueryFilter("HostEnabled", row => row.Enabled || IncludeDisabled);

            modelBuilder
                .Entity<NativeEdge>()
                .HasQueryFilter("HostTenant", row => row.TenantId == TenantId);

            modelBuilder
                .Entity<NativeEdge>()
                .HasQueryFilter("HostEnabled", row => row.Enabled || IncludeDisabled);
        }

        if (UseAccessRuleFilter)
        {
            modelBuilder
                .Entity<NativeNode>()
                .HasQueryFilter(
                    "HostRules",
                    row => AccessRules.Any(rule => rule.GraphId == row.GraphId
                        && rule.NodeId == row.Id
                        && rule.TenantId == TenantId));
        }
    }
}
