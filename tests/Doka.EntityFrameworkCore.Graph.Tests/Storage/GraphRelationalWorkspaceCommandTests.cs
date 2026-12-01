namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Proves native Int64 completion/count contracts without creating billions of fixture rows.</summary>
public sealed partial class GraphRelationalWorkspaceCommandTests
{
    private const string CountSql = "SELECT COUNT(*) FROM \"CountRows\"";

    private sealed class CountContext : DbContext
    {
        public CountContext(
            DbContextOptions<CountContext> options
        )
            : base(options) { }

        protected override void OnModelCreating(
            ModelBuilder model
        )
        {
            model
                .Entity<CountRow>()
                .ToTable("CountRows")
                .HasKey(row => row.Id);

            model
                .Entity<CountRow>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            model.HasGraph<CountGraph>(graph =>
            {
                graph
                    .HasIdentity("native.count.contract")
                    .FixedInstance(1L)
                    .IsDirected()
                    .IsMultigraph();

                graph.Nodes<CountRow>(node => node.HasNodeKey(row => row.Id));
            });
        }
    }

    private sealed class CountGraph : GraphAccess<long, long, long>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class CountRow
    {
        public long Id { get; set; }
    }
}
