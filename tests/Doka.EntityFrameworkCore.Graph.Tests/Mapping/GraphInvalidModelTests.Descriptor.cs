namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphInvalidModelTests
{
    [Fact]
    public void Descriptor_LateRenameOfAnUnselectedOptionalUnindexedCaption_RemainsValid()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        var ranAfterCapture = false;
        using var context = fixture.Create(
            model =>
            {
                MappingDefinitions.ConfigureBasic(model);
                model
                    .Entity<BasicNode>()
                    .Property<string?>("Caption")
                    .HasMaxLength(80)
                    .IsRequired(false);
            },
            conventions: conventions => conventions.Conventions.Add(_ => new MappingFinalizingProbe(model =>
            {
                ranAfterCapture = model.FindAnnotation("Doka:Graph:Manifest") is not null;
                ((IMutableModel)model)
                    .FindEntityType(typeof(BasicNode))!
                    .FindProperty("Caption")!
                    .SetColumnName("late_caption");
            })));

        // Act
        var descriptor = OfflineModelFixture.Descriptor<BasicGraph>(context);

        // Assert
        Assert.True(ranAfterCapture);
        Assert.Equal(
            "late_caption",
            OfflineModelFixture
                .Source<BasicNode>(descriptor)
                .Metadata
                .FindProperty("Caption")!
                .GetColumnName());

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Retains each authoritative role after an identical or rejected replacement declaration.</summary>
    [Theory]
    [InlineData("same")]
    [InlineData("node-key")]
    [InlineData("kind")]
    public void Descriptor_RepeatedIdenticalRoles_AreIdempotentAndConflictingRolesAreRejected(
        string variant
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        Exception? replacementFailure = null;
        using var context = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureBasic(model);
            MappingDefinitions.DeclareBasic(model);
            if (variant is "node-key")
            {
                replacementFailure = Record.Exception(() => model.HasGraph<BasicGraph>(graph =>
                    graph.Nodes<BasicNode>(node => node.HasNodeKey(row => row.StorageId))));
            }
            else if (variant is "kind")
            {
                replacementFailure = Record.Exception(() => model.HasGraph<BasicGraph>(graph => graph.IsUndirected()));
            }
        });

        // Act
        var descriptor = OfflineModelFixture.Descriptor<BasicGraph>(context);

        // Assert
        if (variant is "same")
        {
            Assert.Null(replacementFailure);
        }
        else
        {
            Assert.IsType<InvalidOperationException>(replacementFailure);
        }

        Assert.Equal(3, descriptor.Sources.Count);
        Assert.Equal(
            "Id",
            OfflineModelFixture.Source<BasicNode>(descriptor)
                .Key!.Properties.Single()
                .Name);

        Assert.Equal(GraphKind.Directed, descriptor.Kind);
    }

    /// <summary>Preserves the same declaration owner after consecutive conflicting role replacements.</summary>
    [Fact]
    public void Descriptor_ConsecutiveConflictingRoles_LeaveTheOriginalDefinitionUnchanged()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        Exception? nodeKeyFailure = null;
        Exception? graphKindFailure = null;
        using var context = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureBasic(model);
            MappingDefinitions.DeclareBasic(model);

            // WHY: Both failures must occur on this builder before finalization to verify consecutive recovery.
            nodeKeyFailure = Record.Exception(() => model.HasGraph<BasicGraph>(graph =>
                graph.Nodes<BasicNode>(node => node.HasNodeKey(row => row.StorageId))));

            graphKindFailure = Record.Exception(() => model.HasGraph<BasicGraph>(graph => graph.IsUndirected()));
        });

        // Act
        var descriptor = OfflineModelFixture.Descriptor<BasicGraph>(context);

        // Assert
        Assert.Equal(
            "The graph role 'NodeKey' is already configured differently.",
            Assert.IsType<InvalidOperationException>(nodeKeyFailure)
                .Message);

        Assert.Equal(
            "A graph definition cannot select conflicting structural kinds.",
            Assert.IsType<InvalidOperationException>(graphKindFailure)
                .Message);

        Assert.Equal(3, descriptor.Sources.Count);
        Assert.Equal(
            "Id",
            OfflineModelFixture.Source<BasicNode>(descriptor)
                .Key!.Properties.Single()
                .Name);

        Assert.Equal(GraphKind.Directed, descriptor.Kind);
    }

    [Fact]
    public void Descriptor_FailedCallback_KeepsPriorNestedDataAndCostDeclarations()
    {
        // Arrange
        var note = new GraphData<string?>("note");
        Exception? callbackFailure = null;
        var cost = GraphCosts.Int64("hop");
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureBasic(model);
            model.HasGraph<BasicGraph>(graph => graph.Edges<BasicEdge>(edge => edge
                .HasData(note, data => data.Value(row => row.Note))
                .Costs(cost, value => value.Constant(1))));

            callbackFailure = Record.Exception(() => model.HasGraph<BasicGraph>(graph =>
            {
                graph.Edges<BasicEdge>(edge => edge
                    .HasData(note, data => data.SetConstant(row => row.Kind, EdgeKind.Directed))
                    .Costs(GraphCosts.Int64("new-cost"), value => value.Constant(5)));

                graph.Nodes<BasicNode>(node => node.WhereSource(row => row.IsActive));
                throw new CallbackFailure();
            }));
        });

        // Act
        var descriptor = OfflineModelFixture.Descriptor<BasicGraph>(context);
        var edge = OfflineModelFixture.Source<BasicEdge>(descriptor);

        // Assert
        Assert.IsType<CallbackFailure>(callbackFailure);
        Assert.Equal(
            "Note",
            edge
                .Roles
                .Single(role => role.Kind == GraphRoleKind.DataAssignment)
                .Properties
                .Single()
                .Name);

        Assert.Equal(
            1L,
            edge.Roles.Single(role => role.Kind == GraphRoleKind.CostRead)
                .Constant!.Value);

        Assert.DoesNotContain(
            OfflineModelFixture.Source<BasicNode>(descriptor)
                .Roles,
            role => role.Kind == GraphRoleKind.SourceFilter);
    }

    [Fact]
    public void Descriptor_NamedPropertyConfiguredAfterDeclaration_IsResolvedAtFinalization()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureBasicHost(model);
            model.HasGraph<BasicGraph>(graph =>
            {
                graph.IsDirected();
                graph.Instances<BasicScope>(instance => instance.HasGraphKey(row => row.Id));
                graph.Nodes<BasicNode>(node => node
                    .HasGraphKey(row => row.GraphId)
                    .HasNodeKey<long>("LateNodeId"));

                graph.Edges<BasicEdge>(edge => edge
                    .HasGraphKey(row => row.GraphId)
                    .HasSource(row => row.FromId)
                    .HasTarget(row => row.ToId));
            });

            model
                .Entity<BasicNode>()
                .Property<long>("LateNodeId");
        });

        // Act
        var descriptor = OfflineModelFixture.Descriptor<BasicGraph>(context);

        // Assert
        Assert.Equal(
            "LateNodeId",
            OfflineModelFixture
                .Source<BasicNode>(descriptor)
                .Key!
                .Properties
                .Single()
                .Name);

        Assert.True(
            context.Model
                .FindEntityType(typeof(BasicNode))!
                .FindProperty("LateNodeId")!
                .IsShadowProperty());
    }
}
