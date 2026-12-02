namespace Doka.EntityFrameworkCore.Graph.Benchmarks;

/// <summary>Binds one benchmark-case model using the ordinary provider service path.</summary>
public sealed class GraphBenchmarkContext : DbContext
{
    private readonly Action<ModelBuilder> _configure;

    /// <summary>Creates a benchmark Host over its case-owned options and model configuration.</summary>
    public GraphBenchmarkContext(
        DbContextOptions<GraphBenchmarkContext> options,
        Action<ModelBuilder> configure
    )
        : base(options)
    {
        _configure = configure;
    }

    internal object ConfigurationIdentity => _configure;

    /// <inheritdoc />
    protected override void OnModelCreating(
        ModelBuilder modelBuilder
    )
    {
        _configure(modelBuilder);

        if (Database.ProviderName is "Doka.EntityFrameworkCore.MySql")
        {
            // WHY: These owned native fixtures use transactional InnoDB tables. Declare that
            // physical contract on each principal before Graph qualifies original/endpoint witnesses.
            foreach (var entity in modelBuilder.Model.GetEntityTypes())
            {
                var builder = entity.HasSharedClrType
                    ? modelBuilder.SharedTypeEntity(entity.Name, entity.ClrType)
                    : modelBuilder.Entity(entity.ClrType);

                builder.UseStorageEngine("InnoDB");
            }
        }
    }
}
