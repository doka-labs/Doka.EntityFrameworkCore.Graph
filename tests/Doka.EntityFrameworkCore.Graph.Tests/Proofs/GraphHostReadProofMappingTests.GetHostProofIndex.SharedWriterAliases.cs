namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostReadProofMappingTests
{
    /// <summary>Indexes propagated generated domains and real table-sharing aliases without an entry scan.</summary>
    [Fact]
    public void GetHostProofIndex_SharedWriterAliases_KeepTheActualDomainSlotsAndGeneratedFkOutputs()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            Configure(model);
            model
                .Entity<CoverageScope>()
                .Property(row => row.Id)
                .ValueGeneratedOnAdd();

            model
                .Entity<CoverageNode>()
                .HasOne<CoverageScope>()
                .WithMany()
                .HasForeignKey(row => row.ScopeId);

            model
                .Entity<CoverageRuleAlias>()
                .ToTable("CoverageRules")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.Id);

            model
                .Entity<CoverageRule>()
                .Property(row => row.ScopeId)
                .HasColumnName("ScopeId");

            model
                .Entity<CoverageRuleAlias>()
                .Property(row => row.ScopeId)
                .HasColumnName("ScopeId");

            model
                .Entity<CoverageRule>()
                .HasOne<CoverageRuleAlias>()
                .WithOne()
                .HasForeignKey<CoverageRuleAlias>(row => row.Id);
        });

        // Act
        var index = GraphModelMapping.GetHostProofIndex(context.Model);
        var dependency = context.Model.FindEntityType(typeof(CoverageRule))!;
        var alias = context.Model.FindEntityType(typeof(CoverageRuleAlias))!;
        var actual = index.Find(alias)!;
        var binding = Assert.Single(actual.DomainBindings);
        var domain = dependency.FindProperty(nameof(CoverageRule.ScopeId))!;

        // Assert
        Assert.Equal(domain.GetColumnName(), alias.FindProperty(nameof(CoverageRuleAlias.ScopeId))!.GetColumnName());
        Assert.Same(alias.FindProperty(nameof(CoverageRuleAlias.ScopeId)), binding.Properties[domain]);
        Assert.Contains(
            actual.GeneratedOutputs,
            property => property.Metadata.Name == nameof(CoverageRuleAlias.ScopeId)
                && property.OutputRoles.HasFlag(GraphHostProofAddressRole.Graph));

        Assert.Contains(
            index.Find(dependency)!.GeneratedOutputs,
            property => property.Metadata == domain && property.OutputRoles.HasFlag(GraphHostProofAddressRole.Graph));

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Shares source/owner aliases while excluding unrelated payload from selected snapshots.</summary>
    [Fact]
    public void GetHostProofIndex_CoveredSourceAndOwnerAliases_ReuseActualSlotsWithoutBroadeningPayloadSnapshots()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => ConfigureSourceBindings(model, aliases: true));

        // Act
        var index = GraphModelMapping.GetHostProofIndex(context.Model);
        var definition = index.Definitions.Single();
        var node = definition.Sources.Single(item => item.Kind is GraphSourceKind.HostNode);
        var owner = definition.HostReadProofs.Single()
            .OwnerSource!;

        var nodeAlias = context.Model.FindEntityType(typeof(BoundSourceNodeAlias))!;
        var ownerAlias = context.Model.FindEntityType(typeof(BoundScopeAlias))!;
        var nodeSelection = index.Find(nodeAlias)!;
        var nodeBinding = nodeSelection.DomainBindings.Single();
        var ownerBinding = index.Find(ownerAlias)!.DomainBindings.Single();

        // Assert
        Assert.Same(node, nodeBinding.Source);
        Assert.Same(owner, ownerBinding.Source);
        Assert.Same(
            nodeAlias.FindProperty(nameof(BoundSourceNodeAlias.ScopeId)),
            nodeBinding.Properties[node.GraphKey!.Properties.Single()
                .Metadata]);

        Assert.Same(
            ownerAlias.FindProperty(nameof(BoundScopeAlias.Id)),
            ownerBinding.Properties[owner.GraphKey!.Properties.Single()
                .Metadata]);

        Assert.Contains(
            nodeSelection.Properties,
            property => property.Metadata == nodeAlias.FindProperty(nameof(BoundSourceNodeAlias.Enabled)));

        Assert.DoesNotContain(
            nodeSelection.Properties,
            property => property.Metadata == nodeAlias.FindProperty(nameof(BoundSourceNodeAlias.Payload)));

        Assert.Contains(
            nodeBinding.Dependency.WriteProperties,
            property => property.Name == nameof(BoundSourceNode.Payload));

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Keeps explicit dependencies conservative even when an input is absent from graph roles.</summary>
    [Fact]
    public void GetHostProofIndex_ExplicitDependencyWriteFootprint_RemainsCompleteForUnconsumedMappedInputs()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => Configure(model));

        // Act
        var index = GraphModelMapping.GetHostProofIndex(context.Model);
        var dependency = index
            .Definitions
            .Single()
            .HostReadProofs
            .Single()
            .Dependencies
            .Single();

        var binding = index.Find(dependency.Metadata)!.DomainBindings.Single();

        // Assert
        Assert.Null(binding.Source);
        Assert.Equal(
            dependency
                .Metadata
                .GetProperties()
                .OrderBy(property => property.Name, StringComparer.Ordinal),
            binding.SelectedWriteProperties.OrderBy(property => property.Name, StringComparer.Ordinal));

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
