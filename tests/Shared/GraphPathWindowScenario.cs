namespace Doka.Graph.Testing;

/// <summary>Defines the same scoped integral path and direct cost role on every native target.</summary>
internal static class GraphPathWindowScenario
{
    internal static readonly GraphDurations Duration = new("travel");
    internal static readonly GraphCosts<long> PriceCosts = GraphCosts.Int64("price");

    internal static void Configure(
        ModelBuilder model
    )
    {
        model
            .Entity<Instance>()
            .ToTable("WindowInstances")
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<Node>()
            .ToTable("WindowNodes")
            .HasKey(row => new
            {
                row.Scope,
                row.Id,
            });

        model
            .Entity<Edge>()
            .ToTable("WindowEdges")
            .HasKey(row => new
            {
                row.Scope,
                row.Origin,
                row.Destination,
            });

        model.HasGraph<WindowGraph>(graph =>
        {
            graph
                .IsDirected()
                .AllowSelfEdges();

            graph.Instances<Instance>(instance => instance.HasGraphKey(row => row.Id));
            graph.Nodes<Node>(node => node
                .HasGraphKey(row => row.Scope)
                .HasNodeKey(row => row.Id));

            graph.Edges<Edge>(edge => edge
                .HasGraphKey(row => row.Scope)
                .HasSource(row => row.Origin)
                .HasTarget(row => row.Destination)
                .Durations(Duration, duration => duration.Read(row => TimeSpan.FromTicks(row.Price)))
                .Costs(PriceCosts, cost => cost.Read(row => row.Price)));
        });
    }

    internal sealed class WindowGraph : GraphAccess<long, long>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class Instance
    {
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class Node
    {
        public long Scope { get; set; }
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class Edge
    {
        public long Scope { get; set; }
        public long Origin { get; set; }
        public long Destination { get; set; }
        public long Price { get; set; }
    }
}
