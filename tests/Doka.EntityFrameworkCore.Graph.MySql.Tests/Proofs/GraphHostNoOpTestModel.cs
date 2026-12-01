namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Uses independent dependency domains with one suitable mapped Host proof owner.</summary>
internal static class GraphHostNoOpTestModel
{
    internal static void Configure(
        ModelBuilder model
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        GraphHostSaveTestModel.ConfigureOwner(model);
        model
            .Entity<RuleA>()
            .ToTable("HostNoOpRulesA")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<RuleA>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<RuleB>()
            .ToTable("HostNoOpRulesB")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<RuleB>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model.HasGraph<GraphA>(graph =>
        {
            graph
                .IsDirected()
                .AllowSelfEdges();

            graph.Instances<GraphHostSaveTestModel.Owner>(source => source
                .HasGraphKey(row => row.Id)
                .HasVersion(row => row.Revision)
                .HasIncarnation(row => row.Incarnation));

            graph.Nodes<NativeNode>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.Edges<NativeEdge>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasSource(row => row.FromId)
                .HasTarget(row => row.ToId));

            graph.HasHostReadProof<long>(
                "a",
                proof => proof
                    .FromInstance<GraphHostSaveTestModel.Owner>()
                    .Nodes<NativeNode>()
                    .Edges<NativeEdge>()
                    .Dependency<RuleA>(row => row.GraphId));
        });

        model.HasGraph<GraphB>(graph =>
        {
            graph
                .IsDirected()
                .AllowSelfEdges();

            graph.Instances<GraphHostSaveTestModel.Owner>(source => source
                .HasGraphKey(row => row.Id)
                .HasVersion(row => row.Revision)
                .HasIncarnation(row => row.Incarnation));

            graph.Nodes<NativeNode>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.Edges<NativeEdge>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasSource(row => row.FromId)
                .HasTarget(row => row.ToId));

            graph.HasHostReadProof<long>(
                "b",
                proof => proof
                    .FromInstance<GraphHostSaveTestModel.Owner>()
                    .Nodes<NativeNode>()
                    .Edges<NativeEdge>()
                    .Dependency<RuleB>(row => row.GraphId));
        });
    }

    /// <summary>Declares the first independently covered dependency.</summary>
    public sealed class GraphA : GraphAccess<long, long>;

    /// <summary>Declares the second independently covered dependency.</summary>
    public sealed class GraphB : GraphAccess<long, long>;

    /// <summary>Provides the first explicit complete-writer dependency.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class RuleA
    {
        /// <summary>Gets or sets its actual physical identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets its mapped proof domain.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the field explicitly written with its current native value.</summary>
        public long Value { get; set; }
    }

    /// <summary>Provides the second explicit complete-writer dependency.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class RuleB
    {
        /// <summary>Gets or sets its actual physical identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets its mapped proof domain.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets its independently changed field.</summary>
        public long Value { get; set; }
    }
}
