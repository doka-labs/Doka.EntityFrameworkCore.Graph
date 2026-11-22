namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Checks complete node-reference qualification without reading native rows or evaluating inputs.</summary>
public sealed class GraphNodeMutationQualificationTests
{
    private static readonly GraphData<string> s_data = new("node.reference.scope");

    /// <summary>Keeps unknown native instance comparison visible on plain and typed node descriptions.</summary>
    [Theory]
    [InlineData(GraphNodeMutationOperation.Ensure, false)]
    [InlineData(GraphNodeMutationOperation.Ensure, true)]
    [InlineData(GraphNodeMutationOperation.Remove, false)]
    [InlineData(GraphNodeMutationOperation.Remove, true)]
    [InlineData(GraphNodeMutationOperation.ReadVersion, false)]
    [InlineData(GraphNodeMutationOperation.ReadVersion, true)]
    public void InspectSupport_UnknownNodeReferenceComparison_RemainsVisibleInOperationInspection(
        GraphNodeMutationOperation operation,
        bool typed
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(Configure);
        var source = context
            .Graph<PreflightGraph>()
            .InGraph("alpha");

        var consumer = context
            .Graph<PreflightGraph>()
            .InGraph("ALPHA");

        var writer = consumer.Mutations();
        var addressed = writer.Node(new NodeReference<string, long>(source.Reference, 17L));
        var local = writer.Node(17L);

        // Act
        var referenceSupport = typed
            ? addressed
                .WithData(s_data)
                .InspectSupport(operation)
            : addressed.InspectSupport(operation);

        var localSupport = typed
            ? local
                .WithData(s_data)
                .InspectSupport(operation)
            : local.InspectSupport(operation);

        // Assert
        Assert.Contains(
            referenceSupport.Requirements,
            requirement => requirement.Code is "GraphInstanceComparisonRequired");

        Assert.DoesNotContain(
            localSupport.Requirements,
            requirement => requirement.Code is "GraphInstanceComparisonRequired");

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Includes reference comparison in each inherited typed node-data terminal's inspection.</summary>
    [Theory]
    [InlineData(GraphDataMutationOperation.Replace)]
    [InlineData(GraphDataMutationOperation.Update)]
    public void InspectSupport_UnknownNodeReferenceComparison_RemainsVisibleInDataInspection(
        GraphDataMutationOperation operation
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(Configure);
        var source = context
            .Graph<PreflightGraph>()
            .InGraph("alpha");

        var consumer = context
            .Graph<PreflightGraph>()
            .InGraph("ALPHA");

        GraphDataMutation<string> addressed = consumer
            .Mutations()
            .Node(new NodeReference<string, long>(source.Reference, 17L))
            .WithData(s_data);

        GraphDataMutation<string> local = consumer
            .Mutations()
            .Node(17L)
            .WithData(s_data);

        // Act
        var referenceSupport = addressed.InspectSupport(operation);
        var localSupport = local.InspectSupport(operation);

        // Assert
        Assert.Contains(
            referenceSupport.Requirements,
            requirement => requirement.Code is "GraphInstanceComparisonRequired");

        Assert.DoesNotContain(
            localSupport.Requirements,
            requirement => requirement.Code is "GraphInstanceComparisonRequired");

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    private static void Configure(
        ModelBuilder model
    )
    {
        model
            .Entity<PreflightInstance>()
            .ToTable("NodePreflightInstances")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<PreflightInstance>()
            .Property(row => row.Id)
            .HasMaxLength(32)
            .UseCollation("utf8mb4_unicode_ci");

        model
            .Entity<PreflightNode>()
            .ToTable("NodePreflightNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<PreflightNode>()
            .Property(row => row.GraphId)
            .HasMaxLength(32)
            .UseCollation("utf8mb4_unicode_ci");

        model.HasGraph<PreflightGraph>(graph =>
        {
            graph.IsDirected();
            graph.Instances<PreflightInstance>(source => source.HasGraphKey(row => row.Id));
            graph.Nodes<PreflightNode>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id)
                .HasData(s_data, data => data.Value(row => row.Payload)));
        });
    }

    /// <summary>Declares a node-only graph whose text instance comparison remains native and unknown.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class PreflightGraph : GraphAccess<string, long> { }

    /// <summary>Supplies the actual mapped instance key for metadata inspection.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class PreflightInstance
    {
        /// <summary>Gets or sets the complete mapped instance key.</summary>
        public string Id { get; set; } = string.Empty;
    }

    /// <summary>Separates the node data assignment from protected identity and scope coordinates.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class PreflightNode
    {
        /// <summary>Gets or sets the physical and canonical node identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the complete owning graph-instance key.</summary>
        public string GraphId { get; set; } = string.Empty;

        /// <summary>Gets or sets an ordinary mapped node data value.</summary>
        public string Payload { get; set; } = string.Empty;
    }
}
