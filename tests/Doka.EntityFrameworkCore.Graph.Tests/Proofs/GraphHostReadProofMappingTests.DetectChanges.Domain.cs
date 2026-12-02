namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostReadProofMappingTests
{
    /// <summary>Uses a single actual mapped projection for both old and current update-entry property views.</summary>
    [Fact]
    public void DetectChanges_Domain_MoveReadsOneBoundPropertyThroughBothUpdateEntryViews()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => Configure(model));
        var rule = new CoverageRule
        {
            Id = 17,
            ScopeId = 7,
            NodeId = 3,
        };

        context.Attach(rule);
        var binding = Assert.Single(
            GraphModelMapping
                .GetHostProofIndex(context.Model)
                .Find(context.Model.FindEntityType(typeof(CoverageRule))!)!.DomainBindings);

        var domain = Assert.Single(binding.Dependency.DomainKey.Properties)
            .Metadata;

        var entry = context
            .GetService<IUpdateAdapterFactory>()
            .Create()
            .Entries
            .Single();

        // Act
        rule.ScopeId = 11;
        context.ChangeTracker.DetectChanges();
        var original = entry.GetOriginalValue(binding.Properties[domain]);
        var current = entry.GetCurrentValue(binding.Properties[domain]);

        // Assert
        Assert.Equal(7L, original);
        Assert.Equal(11L, current);
        Assert.Single(binding.Dependency.DomainKey.Properties);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>
    /// Retains distinct projections on one root and coalesces exact repeats before index publication.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DetectChanges_OneWriterRoot_KeepsBothOriginalAndCurrentDomainProjections(
        bool reverse
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => ConfigureMultiDomain(model, reverse));
        var rule = new MultiDomainRule
        {
            Id = 23,
            SourceScopeId = 7,
            TargetScopeId = 11,
        };

        context.Attach(rule);
        var entry = context
            .GetService<IUpdateAdapterFactory>()
            .Create()
            .Entries
            .Single();

        var index = GraphModelMapping.GetHostProofIndex(context.Model);
        var bindings = index.Find(entry.EntityType)!.DomainBindings;

        // Act
        rule.SourceScopeId = 13;
        rule.TargetScopeId = 17;
        context.ChangeTracker.DetectChanges();
        var original = bindings
            .Select(binding => (long)entry.GetOriginalValue(
                binding.Properties[
                    binding.Dependency.DomainKey.Properties.Single()
                        .Metadata])!)
            .Order()
            .ToArray();

        var current = bindings
            .Select(binding => (long)entry.GetCurrentValue(
                binding.Properties[
                    binding.Dependency.DomainKey.Properties.Single()
                        .Metadata])!)
            .Order()
            .ToArray();

        // Assert
        Assert.Equal(2, bindings.Count);
        Assert.Equal(
            2,
            Assert
                .Single(index.Definitions)
                .HostReadProofs[0].Dependencies
                .Count);

        Assert.All(bindings, binding => Assert.Same(entry.EntityType, binding.Dependency.Metadata));
        Assert.Equal(s_keys7And11, original);
        Assert.Equal(s_keys13And17, current);
        Assert.Equal(
            new[] { nameof(MultiDomainRule.SourceScopeId), nameof(MultiDomainRule.TargetScopeId) },
            bindings
                .Select(binding => binding.Dependency.DomainKey.Properties.Single()
                    .Name)
                .Order(StringComparer.Ordinal));

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Reuses source/owner projections for real old/current entry views, including a fixed graph.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DetectChanges_CoveredSourceAndOwnerWrites_KeepTheirActualDomainProjection(
        bool fixedGraph
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => ConfigureSourceBindings(model, fixedGraph));
        var node = new BoundSourceNode
        {
            StorageId = 17,
            ScopeId = 7,
            Id = 3,
            Enabled = true,
        };

        context.Attach(node);
        var scope = fixedGraph
            ? null
            : new CoverageScope
            {
                Id = 7,
                Revision = 1,
                Incarnation = Guid.NewGuid(),
            };

        if (scope is not null)
        {
            context.Attach(scope);
        }

        var adapter = context
            .GetService<IUpdateAdapterFactory>()
            .Create();

        var entry = adapter.Entries.Single(item => item.EntityType.ClrType == typeof(BoundSourceNode));
        var index = GraphModelMapping.GetHostProofIndex(context.Model);
        var definition = index.Definitions.Single();
        var proof = definition.HostReadProofs.Single();
        var source = definition.Sources.Single(item => item.Kind is GraphSourceKind.HostNode);
        var binding = index.Find(entry.EntityType)!.DomainBindings.Single();

        // Act
        node.ScopeId = 11;
        node.Enabled = false;

        if (scope is not null)
        {
            scope.Revision++;
        }

        adapter.DetectChanges();

        // Assert
        Assert.Empty(proof.Dependencies);
        Assert.Same(source, binding.Source);
        Assert.Same(source.Metadata, binding.Dependency.Metadata);
        Assert.Equal(17L, entry.GetCurrentValue(binding.Properties[binding.Dependency.PhysicalLocator[0].Metadata]));

        if (fixedGraph)
        {
            Assert.Empty(binding.Dependency.DomainKey.Properties);
            Assert.Equal(
                7L,
                Assert.Single(binding.Dependency.DomainKey.Components)
                    .Literal!.Value);

            var privateEntity = context.Model.FindEntityType(
                GraphConstraintReconciler.ProofEntityName(
                    definition.Identity,
                    null))!;

            Assert.Empty(index.Find(privateEntity)!.DomainBindings);
        }
        else
        {
            Assert.Same(source.GraphKey, binding.Dependency.DomainKey);
            var key = binding.Properties[binding.Dependency.DomainKey.Properties.Single()
                .Metadata];

            var ownerEntry = adapter.Entries.Single(item => item.EntityType.ClrType == typeof(CoverageScope));
            var ownerBinding = index.Find(ownerEntry.EntityType)!.DomainBindings.Single();
            var ownerKey = ownerBinding.Properties[ownerBinding.Dependency.DomainKey.Properties.Single()
                .Metadata];

            Assert.Equal(7L, entry.GetOriginalValue(key));
            Assert.Equal(11L, entry.GetCurrentValue(key));
            Assert.Same(proof.OwnerSource, ownerBinding.Source);
            Assert.Same(proof.OwnerSource!.GraphKey, ownerBinding.Dependency.DomainKey);
            Assert.Equal(7L, ownerEntry.GetOriginalValue(ownerKey));
            Assert.Equal(7L, ownerEntry.GetCurrentValue(ownerKey));
            Assert.True(
                ownerEntry.IsModified(
                    proof.HostVersion!.Properties.Single()
                        .Metadata));
        }

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Protects an actual global-filter input even without a Graph source predicate.</summary>
    [Fact]
    public void DetectChanges_Global_FilterRowInputIsARelevantSelectedWriteWithoutWhereSource()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            ConfigureSourceBindings(model, sourcePredicate: false);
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

        context.Attach(node);
        var adapter = context
            .GetService<IUpdateAdapterFactory>()
            .Create();

        var entry = adapter.Entries.Single(item => item.EntityType.ClrType == typeof(BoundSourceNode));
        var index = GraphModelMapping.GetHostProofIndex(context.Model);
        var source = index
            .Definitions
            .Single()
            .Sources
            .Single(item => item.Kind is GraphSourceKind.HostNode);

        var selection = index.Find(entry.EntityType)!;

        // Act
        node.Enabled = false;
        adapter.DetectChanges();
        var relevant = GraphHostMutationPlan.WritesSelected(entry, selection);

        // Assert
        Assert.True(relevant);
        Assert.DoesNotContain(source.Roles, role => role.Kind is GraphRoleKind.SourceFilter);
        Assert.NotEmpty(entry.EntityType.GetDeclaredQueryFilters());
        Assert.Contains(
            selection.Properties,
            property => property.Metadata == entry.EntityType.FindProperty(nameof(BoundSourceNode.Enabled)));

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Separates independent owner components while retaining the global admission union.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DetectChanges_BindingWriteFootprints_KeepIndependentOwnerComponentsSeparate(
        bool aliases
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => ConfigureIndependentOwners(model, aliases));
        var owner = new IndependentOwner
        {
            Id = 7,
            V1 = 1,
            V2 = 2,
            I1 = Guid.NewGuid(),
            I2 = Guid.NewGuid(),
        };

        context.Attach(owner);
        var alias = aliases
            ? new IndependentOwnerAlias
            {
                Id = owner.Id,
                FirstRevision = owner.V1,
                SecondRevision = owner.V2,
                FirstIncarnation = owner.I1,
                SecondIncarnation = owner.I2,
            }
            : null;

        if (alias is not null)
        {
            context.Attach(alias);
        }

        var adapter = context
            .GetService<IUpdateAdapterFactory>()
            .Create();

        var entry = adapter.Entries.Single(item => item.EntityType.ClrType
            == (aliases
                ? typeof(IndependentOwnerAlias)
                : typeof(IndependentOwner)));

        var selection = GraphModelMapping
            .GetHostProofIndex(context.Model)
            .Find(entry.EntityType)!;

        var first = selection.DomainBindings.Single(binding =>
            binding.Definition.AccessType == typeof(FirstOwnerGraph));

        var second = selection.DomainBindings.Single(binding =>
            binding.Definition.AccessType == typeof(SecondOwnerGraph));

        // Act
        if (alias is not null)
        {
            alias.FirstRevision++;
        }
        else
        {
            owner.V1++;
        }

        adapter.DetectChanges();
        var globallyRelevant = GraphHostMutationPlan.WritesSelected(entry, selection);

        // Assert
        var v1 = entry.EntityType.FindProperty(
            aliases
                ? nameof(IndependentOwnerAlias.FirstRevision)
                : nameof(IndependentOwner.V1))!;

        var v2 = entry.EntityType.FindProperty(
            aliases
                ? nameof(IndependentOwnerAlias.SecondRevision)
                : nameof(IndependentOwner.V2))!;

        Assert.True(globallyRelevant);
        Assert.Contains(selection.Properties, property => property.Metadata == v1);
        Assert.Contains(selection.Properties, property => property.Metadata == v2);
        Assert.Contains(v1, first.SelectedWriteProperties);
        Assert.DoesNotContain(v2, first.SelectedWriteProperties);
        Assert.Contains(v2, second.SelectedWriteProperties);
        Assert.DoesNotContain(v1, second.SelectedWriteProperties);
        Assert.Contains(first.SelectedWriteProperties, entry.IsModified);
        Assert.DoesNotContain(second.SelectedWriteProperties, entry.IsModified);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
