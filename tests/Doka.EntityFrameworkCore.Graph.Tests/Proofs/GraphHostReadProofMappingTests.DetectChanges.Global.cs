namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostReadProofMappingTests
{
    /// <summary>Projects global-filter participation to the actual shared writer slot.</summary>
    [Fact]
    public void DetectChanges_Global_FilterSharedAliasWriteUsesTheActualSelectedSlot()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            ConfigureSourceBindings(model, aliases: true, sourcePredicate: false);
            model
                .Entity<BoundSourceNode>()
                .HasQueryFilter(row => row.Enabled);
        });

        var node = new BoundSourceNode
        {
            StorageId = 17,
            ScopeId = 7,
            Id = 3,
            Enabled = true,
        };

        var alias = new BoundSourceNodeAlias
        {
            StorageId = 17,
            ScopeId = 7,
            Enabled = true,
        };

        context.Attach(node);
        context.Attach(alias);
        var adapter = context
            .GetService<IUpdateAdapterFactory>()
            .Create();

        var entry = adapter.Entries.Single(item => item.EntityType.ClrType == typeof(BoundSourceNodeAlias));
        var selection = GraphModelMapping
            .GetHostProofIndex(context.Model)
            .Find(entry.EntityType)!;

        // Act
        alias.Enabled = false;
        adapter.DetectChanges();
        var relevant = GraphHostMutationPlan.WritesSelected(entry, selection);

        // Assert
        var enabled = entry.EntityType.FindProperty(nameof(BoundSourceNodeAlias.Enabled))!;

        Assert.True(relevant);
        Assert.Contains(
            enabled,
            selection.DomainBindings.Single()
                .SelectedWriteProperties);

        Assert.DoesNotContain(
            entry.EntityType.FindProperty(nameof(BoundSourceNodeAlias.Payload))!,
            selection.DomainBindings.Single()
                .SelectedWriteProperties);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Includes a consumed source's filter declared only on its actual EF base type.</summary>
    [Fact]
    public void DetectChanges_InheritedGlobal_FilterInputIsSelectedForTheActualDerivedSource()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            model
                .Entity<FilterBase>()
                .ToTable("InheritedFilterNodes")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.StorageId);

            model
                .Entity<FilterBase>()
                .Property(row => row.StorageId)
                .ValueGeneratedNever();

            model
                .Entity<FilterBase>()
                .HasQueryFilter(row => row.Enabled);

            model
                .Entity<InheritedFilterNode>()
                .HasBaseType<FilterBase>();

            model
                .Entity<CoverageScope>()
                .ToTable("InheritedFilterScopes")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.Id);

            model.HasGraph<InheritedFilterGraph>(graph =>
            {
                graph.IsDirected();
                graph.Instances<CoverageScope>(instance => instance
                    .HasGraphKey(row => row.Id)
                    .HasVersion(row => row.Revision)
                    .HasIncarnation(row => row.Incarnation));

                graph.HostNodes<InheritedFilterNode>(source => source
                    .HasGraphKey(row => row.ScopeId)
                    .HasNodeKey(row => row.Id));

                graph.HasHostReadProof<long>(
                    "inherited",
                    proof => proof
                        .FromInstance<CoverageScope>()
                        .HostNodes<InheritedFilterNode>());
            });
        });

        var node = new InheritedFilterNode
        {
            StorageId = 17,
            ScopeId = 7,
            Id = 3,
            Enabled = true,
        };

        context.Attach(node);
        var adapter = context
            .GetService<IUpdateAdapterFactory>()
            .Create();

        var entry = adapter.Entries.Single(item => item.EntityType.ClrType == typeof(InheritedFilterNode));
        var selection = GraphModelMapping
            .GetHostProofIndex(context.Model)
            .Find(entry.EntityType)!;

        // Act
        node.Enabled = false;
        adapter.DetectChanges();
        var relevant = GraphHostMutationPlan.WritesSelected(entry, selection);

        // Assert
        Assert.True(relevant);
        Assert.Empty(entry.EntityType.GetDeclaredQueryFilters());
        Assert.NotEmpty(entry.EntityType.BaseType!.GetDeclaredQueryFilters());
        Assert.Contains(
            entry.EntityType.FindProperty(nameof(FilterBase.Enabled))!,
            selection.DomainBindings.Single()
                .SelectedWriteProperties);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Keeps actual relationship and foreign facts without inferring writer authority.</summary>
    [Fact]
    public void DetectChanges_IndirectGlobal_FilterInputsUseActualRelationshipsAndDeclaredForeignCoverage()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            model
                .Entity<NavigationFilterNode>()
                .ToTable("NavigationFilterNodes")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.StorageId);

            model
                .Entity<NavigationFilterNode>()
                .Property(row => row.StorageId)
                .ValueGeneratedNever();

            model
                .Entity<NavigationFilterNode>()
                .HasOne(row => row.Rule)
                .WithMany()
                .HasForeignKey(row => row.RuleId);

            model
                .Entity<NavigationFilterNode>()
                .HasQueryFilter(row => row.Rule.Enabled);

            model
                .Entity<NavigationFilterRule>()
                .ToTable("NavigationFilterRules")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.Id);

            model
                .Entity<NavigationFilterRule>()
                .Property(row => row.Payload)
                .HasMaxLength(256);

            model
                .Entity<CoverageScope>()
                .ToTable("NavigationFilterScopes")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.Id);

            model.HasGraph<NavigationFilterGraph>(graph =>
            {
                graph.IsDirected();
                graph.Instances<CoverageScope>(instance => instance
                    .HasGraphKey(row => row.Id)
                    .HasVersion(row => row.Revision)
                    .HasIncarnation(row => row.Incarnation));

                graph.HostNodes<NavigationFilterNode>(source => source
                    .HasGraphKey(row => row.ScopeId)
                    .HasNodeKey(row => row.Id));

                graph.HasHostReadProof<long>(
                    "navigation",
                    proof => proof
                        .FromInstance<CoverageScope>()
                        .HostNodes<NavigationFilterNode>()
                        .Dependency<NavigationFilterRule>(row => row.ScopeId));
            });
        });

        var node = new NavigationFilterNode
        {
            StorageId = 17,
            ScopeId = 7,
            Id = 3,
            RuleId = 4,
            Rule = new NavigationFilterRule
            {
                Id = 4,
                ScopeId = 7,
                Enabled = true,
            },
        };

        context.Attach(node);
        var adapter = context
            .GetService<IUpdateAdapterFactory>()
            .Create();

        var entry = adapter.Entries.Single(item => item.EntityType.ClrType == typeof(NavigationFilterNode));
        var index = GraphModelMapping.GetHostProofIndex(context.Model);
        var definition = index.Definitions.Single();
        var source = definition.Sources.Single(item => item.Kind is GraphSourceKind.HostNode);
        var rule = context.Model.FindEntityType(typeof(NavigationFilterRule))!;
        var selection = index.Find(entry.EntityType)!;

        // Act
        node.RuleId = 5;
        adapter.DetectChanges();
        var relevant = GraphHostMutationPlan.WritesSelected(entry, selection);
        var inputs = GraphModelFactSelection.SelectedProperties(source);

        // Assert
        Assert.True(relevant);
        Assert.Contains(entry.EntityType.FindProperty(nameof(NavigationFilterNode.RuleId))!, inputs);
        Assert.Contains(rule.FindProperty(nameof(NavigationFilterRule.Id))!, inputs);
        Assert.Contains(rule.FindProperty(nameof(NavigationFilterRule.Enabled))!, inputs);
        Assert.Contains(
            entry.EntityType.FindProperty(nameof(NavigationFilterNode.RuleId))!,
            selection.DomainBindings.Single()
                .SelectedWriteProperties);

        Assert.Null(
            index.Find(rule)!.DomainBindings.Single()
                .Source);

        Assert.Contains(
            rule.FindProperty(nameof(NavigationFilterRule.Payload))!,
            index.Find(rule)!.DomainBindings.Single()
                .SelectedWriteProperties);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
