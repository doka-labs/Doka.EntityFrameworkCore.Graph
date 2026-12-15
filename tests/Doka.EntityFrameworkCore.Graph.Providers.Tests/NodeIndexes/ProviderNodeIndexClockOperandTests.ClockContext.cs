namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderNodeIndexClockOperandTests
{
    /// <summary>Uses PostgreSQL UTC timestamps with explicit microsecond precision.</summary>
    public sealed class ClockContext : DbContext
    {
        /// <summary>Uses the provider fixture's real connection and graph registration.</summary>
        public ClockContext(
            DbContextOptions<ClockContext> options
        ) : base(options) { }

        /// <inheritdoc />
        protected override void OnModelCreating(
            ModelBuilder modelBuilder
        )
        {
            ConfigureRows(modelBuilder);
            ConfigureGraph(modelBuilder);
        }

        private static void ConfigureRows(
            ModelBuilder modelBuilder
        )
        {
            modelBuilder
                .Entity<Instance>()
                .HasKey(row => row.Id);

            modelBuilder
                .Entity<Node>()
                .HasKey(row => new
                {
                    row.GraphId,
                    row.Id,
                });

            modelBuilder
                .Entity<Node>()
                .Property(row => row.Clock)
                .HasColumnType("timestamp(6) with time zone")
                .HasPrecision(6);

            modelBuilder
                .Entity<Node>()
                .Property(row => row.OffsetClock)
                .HasColumnType("timestamp(6) with time zone")
                .HasPrecision(6);

            modelBuilder
                .Entity<Node>()
                .Property(row => row.Time)
                .HasColumnType("time(6) without time zone");

            modelBuilder
                .Entity<Node>()
                .Property(row => row.Duration)
                .HasColumnType("interval");
        }

        private static void ConfigureGraph(
            ModelBuilder modelBuilder
        )
        {
            modelBuilder.HasGraph<ClockGraph>(graph =>
            {
                graph.IsDirected();
                graph.Instances<Instance>(source => source.HasGraphKey(row => row.Id));
                graph.Nodes<Node>(source =>
                {
                    source
                        .HasGraphKey(row => row.GraphId)
                        .HasNodeKey(row => row.Id);

                    source.HasOrderedIndex<DateTime>(
                        "clock-process",
                        index => index
                            .UseStorage(GraphNodeIndexStorage.Process)
                            .WithVisibility(GraphNodeIndexVisibility.Fixed)
                            .Key(row => row.Clock));

                    source.HasOrderedIndex<DateTime>(
                        "clock-database",
                        index => index
                            .UseStorage(GraphNodeIndexStorage.Database)
                            .WithVisibility(GraphNodeIndexVisibility.Fixed)
                            .Key(row => row.Clock));

                    source.HasOrderedIndex<DateTimeOffset>(
                        "offset-process",
                        index => index
                            .UseStorage(GraphNodeIndexStorage.Process)
                            .WithVisibility(GraphNodeIndexVisibility.Fixed)
                            .Key(row => row.OffsetClock));

                    source.HasOrderedIndex<DateTimeOffset>(
                        "offset-database",
                        index => index
                            .UseStorage(GraphNodeIndexStorage.Database)
                            .WithVisibility(GraphNodeIndexVisibility.Fixed)
                            .Key(row => row.OffsetClock));

                    source.HasOrderedIndex<TimeOnly>(
                        "time-process",
                        index => index
                            .UseStorage(GraphNodeIndexStorage.Process)
                            .WithVisibility(GraphNodeIndexVisibility.Fixed)
                            .Key(row => row.Time));

                    source.HasOrderedIndex<TimeOnly>(
                        "time-database",
                        index => index
                            .UseStorage(GraphNodeIndexStorage.Database)
                            .WithVisibility(GraphNodeIndexVisibility.Fixed)
                            .Key(row => row.Time));

                    source.HasOrderedIndex<TimeSpan>(
                        "duration-process",
                        index => index
                            .UseStorage(GraphNodeIndexStorage.Process)
                            .WithVisibility(GraphNodeIndexVisibility.Fixed)
                            .Key(row => row.Duration));

                    source.HasOrderedIndex<TimeSpan>(
                        "duration-database",
                        index => index
                            .UseStorage(GraphNodeIndexStorage.Database)
                            .WithVisibility(GraphNodeIndexVisibility.Fixed)
                            .Key(row => row.Duration));
                });
            });
        }
    }
}
