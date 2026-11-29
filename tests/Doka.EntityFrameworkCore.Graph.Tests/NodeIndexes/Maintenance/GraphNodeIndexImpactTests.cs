namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Qualifies finite live-index admission without opening the database.</summary>
public sealed class GraphNodeIndexImpactTests
{
    /// <summary>Admits only written live inputs, including predicate-only and order-only changes.</summary>
    [Theory]
    [InlineData(nameof(BasicNode.Rank), true)]
    [InlineData(nameof(BasicNode.IsActive), true)]
    [InlineData(nameof(BasicNode.TenantId), true)]
    [InlineData(nameof(BasicNode.Revision), false)]
    public void CaptureEntries_LiveInputs_SelectOnlyAffectedEntries(
        string property,
        bool expected
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => GraphNodeIndexMappingTests.Configure(
            model,
            GraphNodeIndexStorage.Process,
            GraphNodeIndexVisibility.Synchronous));

        var definition = OfflineModelFixture.Descriptor<BasicGraph>(context);
        var node = new BasicNode
        {
            StorageId = 1,
            Id = 1,
            GraphId = Guid.NewGuid(),
            IsActive = true,
        };

        context.Attach(node);
        context
            .Entry(node)
            .Property(property)
            .IsModified = true;

        using var plan = GraphHostMutationPlan.Create(
            context,
            new GraphExecutionScope(new GraphQueryOptions(), TestContext.Current.CancellationToken));

        // Act
        plan.CaptureEntries();
        var changes = plan
            .Entries
            .SelectMany(entry => entry.AdjacencyBindings.SelectMany(binding =>
                GraphNodeIndexImpact.Capture(entry, binding)))
            .ToArray();

        // Assert
        Assert.Equal(expected, plan.HasSelectedWrites);
        Assert.Equal(expected, changes.Length > 0);
        Assert.All(changes, change => Assert.Same(definition, change.Binding.Definition));
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Each input family independently enters admission without another index hiding an omission.</summary>
    [Theory]
    [InlineData("coordinate", nameof(BasicNode.TenantId))]
    [InlineData("order", nameof(BasicNode.TenantId))]
    [InlineData("predicate", nameof(BasicNode.IsActive))]
    public void CaptureEntries_IsolatedInputFamilies_AreAdmitted(
        string role,
        string property
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureBasic(model);
            model.HasGraph<BasicGraph>(graph => graph.Nodes<BasicNode>(node =>
            {
                if (role is "order")
                {
                    node.HasOrderedIndex<long>(
                        "only",
                        index => index
                            .UseStorage(GraphNodeIndexStorage.Process)
                            .WithVisibility(GraphNodeIndexVisibility.Synchronous)
                            .Key(row => row.TenantId));
                }
                else
                {
                    node.HasKdIndex(
                        "only",
                        index =>
                        {
                            index
                                .UseStorage(GraphNodeIndexStorage.Process)
                                .WithVisibility(GraphNodeIndexVisibility.Synchronous);

                            if (role is "predicate")
                            {
                                index
                                    .Axis(row => row.Rank)
                                    .Where(row => row.IsActive);
                            }
                            else
                            {
                                index.Axis(row => row.TenantId);
                            }
                        });
                }
            }));
        });

        _ = OfflineModelFixture.Descriptor<BasicGraph>(context);
        var node = new BasicNode
        {
            StorageId = 1,
            Id = 1,
            GraphId = Guid.NewGuid(),
        };

        context.Attach(node);
        context
            .Entry(node)
            .Property(property)
            .IsModified = true;

        using var plan = GraphHostMutationPlan.Create(
            context,
            new GraphExecutionScope(new GraphQueryOptions(), TestContext.Current.CancellationToken));

        // Act
        plan.CaptureEntries();
        var changes = plan
            .Entries
            .SelectMany(entry => entry.AdjacencyBindings.SelectMany(binding =>
                GraphNodeIndexImpact.Capture(entry, binding)))
            .ToArray();

        // Assert
        Assert.Equal(
            "only",
            Assert.Single(changes)
                .Index.Name);

        Assert.True(plan.HasSelectedWrites);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>A query-output sort value does not enter an otherwise unrelated index-only write footprint.</summary>
    [Fact]
    public void CaptureEntries_Unrelated_DefaultOrderDoesNotAdmitIndexOnlyWrites()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureBasic(model);
            model.HasGraph<BasicGraph>(graph => graph.Nodes<BasicNode>(node => node
                .HasKdIndex(
                    "only",
                    index => index
                        .UseStorage(GraphNodeIndexStorage.Process)
                        .WithVisibility(GraphNodeIndexVisibility.Synchronous)
                        .Axis(row => row.TenantId))));
        });

        _ = OfflineModelFixture.Descriptor<BasicGraph>(context);
        var node = new BasicNode
        {
            StorageId = 1,
            Id = 1,
            GraphId = Guid.NewGuid(),
        };

        context.Attach(node);
        node.Rank = 3;
        using var plan = GraphHostMutationPlan.Create(
            context,
            new GraphExecutionScope(new GraphQueryOptions(), TestContext.Current.CancellationToken));

        // Act
        plan.CaptureEntries();

        // Assert
        Assert.False(plan.HasSelectedWrites);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Freezes the admitted domain before later tracker edits can change the routing decision.</summary>
    [Fact]
    public void CaptureEntries_CapturedDomain_DoesNotFollowLaterTrackerEdits()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => GraphNodeIndexMappingTests.Configure(
            model,
            GraphNodeIndexStorage.Process,
            GraphNodeIndexVisibility.Synchronous));

        _ = OfflineModelFixture.Descriptor<BasicGraph>(context);
        var original = Guid.NewGuid();
        var node = new BasicNode
        {
            StorageId = 1,
            Id = 1,
            GraphId = original,
        };

        context.Attach(node);
        node.Rank = 4;
        using var plan = GraphHostMutationPlan.Create(
            context,
            new GraphExecutionScope(new GraphQueryOptions(), TestContext.Current.CancellationToken));

        // Act
        plan.CaptureEntries();
        node.GraphId = Guid.NewGuid();
        var changes = plan
            .Entries
            .SelectMany(entry => entry.AdjacencyBindings.SelectMany(binding =>
                GraphNodeIndexImpact.Capture(entry, binding)))
            .ToArray();

        // Assert
        Assert.Equal(2, changes.Length);
        Assert.All(
            changes,
            change =>
            {
                Assert.Equal(original, Assert.Single(change.ReadDomain(original: true)));
                Assert.Equal(original, Assert.Single(change.ReadDomain(original: false)));
            });

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Lifecycle admission uses the instance's actual public key for every live index.</summary>
    [Theory]
    [InlineData(EntityState.Added)]
    [InlineData(EntityState.Deleted)]
    public void CaptureEntries_InstanceLifecycle_SelectsEveryLiveIndex(
        EntityState state
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => GraphNodeIndexMappingTests.Configure(
            model,
            GraphNodeIndexStorage.Process,
            GraphNodeIndexVisibility.Synchronous));

        var definition = OfflineModelFixture.Descriptor<BasicGraph>(context);
        var scope = new BasicScope { Id = Guid.NewGuid() };
        context.Entry(scope)
            .State = state;

        using var plan = GraphHostMutationPlan.Create(
            context,
            new GraphExecutionScope(new GraphQueryOptions(), TestContext.Current.CancellationToken));

        // Act
        plan.CaptureEntries();
        var changes = plan
            .Entries
            .SelectMany(entry => entry.AdjacencyBindings.SelectMany(binding =>
                GraphNodeIndexImpact.Capture(entry, binding)))
            .ToArray();

        // Assert
        Assert.Equal(2, changes.Length);
        Assert.All(
            changes,
            change =>
            {
                Assert.Equal(scope.Id, Assert.Single(change.ReadDomain(original: state is EntityState.Deleted)));
                Assert.Contains(change.Binding.Source, definition.Sources);
            });

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Fixed snapshots do not turn ordinary Host saves into synchronous index work.</summary>
    [Fact]
    public void GetHostSaveIndex_FixedIndexes_HaveNoLiveAdmission()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => GraphNodeIndexMappingTests.Configure(
            model,
            GraphNodeIndexStorage.Process));

        _ = OfflineModelFixture.Descriptor<BasicGraph>(context);

        // Act
        var index = GraphModelMapping.GetHostSaveIndex(context.Model);

        // Assert
        Assert.True(index.IsEmpty);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>A live spatial index must not admit inputs used only by a fixed ordered index.</summary>
    [Fact]
    public void Find_MixedVisibility_DoesNotAdmitFixedOnlyInputs()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureBasic(model);
            model.HasGraph<BasicGraph>(graph => graph.Nodes<BasicNode>(node => node
                .HasKdIndex(
                    "spatial",
                    index => index
                        .UseStorage(GraphNodeIndexStorage.Process)
                        .WithVisibility(GraphNodeIndexVisibility.Synchronous)
                        .Axis(row => row.Rank))
                .HasOrderedIndex<long>(
                    "ordered",
                    index => index
                        .UseStorage(GraphNodeIndexStorage.Process)
                        .WithVisibility(GraphNodeIndexVisibility.Fixed)
                        .Key(row => row.TenantId))));
        });

        var definition = OfflineModelFixture.Descriptor<BasicGraph>(context);
        var source = definition.Sources.Single(candidate => candidate.Metadata.ClrType == typeof(BasicNode));

        // Act
        var selection = GraphModelMapping
            .GetHostSaveIndex(context.Model)
            .Find(source.Metadata)!;

        // Assert
        Assert.Contains(selection.Properties, selected => selected.Metadata.Name == nameof(BasicNode.Rank));
        Assert.DoesNotContain(selection.Properties, selected => selected.Metadata.Name == nameof(BasicNode.TenantId));
        Assert.DoesNotContain(
            GraphModelMapping.GetHostSaveIndex(context.Model)
                .Entities,
            entity => entity.Metadata.ClrType == typeof(BasicEdge));

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Process generations protect their transactional revision metadata without persisting points.</summary>
    [Fact]
    public void All_ProcessRevisionOwners_BelongToTheProtectedClosure()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => GraphNodeIndexMappingTests.Configure(
            model,
            GraphNodeIndexStorage.Process,
            GraphNodeIndexVisibility.Synchronous));

        var definition = OfflineModelFixture.Descriptor<BasicGraph>(context);

        // Act
        var protectedSources = GraphRelationalMutationPhysicalSources.All(definition);

        // Assert
        Assert.All(
            definition.NodeIndexes,
            index =>
            {
                Assert.Null(index.Tables);
                var metadata = index.RevisionOwner!.Entity(context.Model);
                Assert.Contains(protectedSources, source => ReferenceEquals(source.Metadata, metadata));
                Assert.DoesNotContain(
                    GraphModelMapping.GetHostSaveIndex(context.Model)
                        .Entities,
                    entity => ReferenceEquals(entity.Metadata, metadata));
            });

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Both fixed and live database indexes protect their complete private storage before writes.</summary>
    [Theory]
    [InlineData(GraphNodeIndexVisibility.Fixed)]
    [InlineData(GraphNodeIndexVisibility.Synchronous)]
    public void All_PrivateTables_BelongToTheExistingProtectedClosure(
        GraphNodeIndexVisibility visibility
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => GraphNodeIndexMappingTests.Configure(
            model,
            GraphNodeIndexStorage.Database,
            visibility));

        var definition = OfflineModelFixture.Descriptor<BasicGraph>(context);

        // Act
        var protectedSources = GraphRelationalMutationPhysicalSources.All(definition);

        // Assert
        foreach (var metadata in definition.NodeIndexes.SelectMany(index => index.Tables!.Entities(context.Model)))
        {
            var source = GraphRelationalMutationPhysicalSources.Get(definition, metadata);
            Assert.Contains(source, protectedSources);
            Assert.True(GraphRelationalMutationPhysicalSources.IsCaptured(definition, source));
        }

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
