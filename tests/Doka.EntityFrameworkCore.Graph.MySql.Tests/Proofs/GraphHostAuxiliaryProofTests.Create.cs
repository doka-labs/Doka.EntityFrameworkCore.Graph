namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostAuxiliaryProofTests
{
    /// <summary>Resolves each exact declared kind once and preserves actual child property aliases.</summary>
    [Theory]
    [MemberData(nameof(Scopes))]
    public async Task Create_ExactAuxiliaryCoverage_UsesOneActualModelAndItsOwnInputCoordinates(
        string target,
        bool ownScope
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, ownScope, includeAuxiliary: true),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();

        // Act
        var binding = GraphBinding.Create(context, typeof(AuxiliaryGraph));
        var proof = binding.Descriptor.HostReadProofs.Single();
        var index = GraphModelMapping.GetHostProofIndex(context.Model);
        var auxiliary = binding
            .Descriptor
            .Sources
            .Where(source => GraphSourceScope.IsAuxiliary(source.Kind))
            .ToArray();

        var reconstructed = binding.Descriptor.Rebind(context.Model);
        var reconstructedIndex = GraphHostProofModelIndex.Create([reconstructed]);

        // Assert
        Assert.Equal(5, proof.SourcePaths.Count);
        Assert.Equal(3, auxiliary.Length);

        foreach (var source in auxiliary)
        {
            Assert.Contains(source.Path, proof.SourcePaths);
            var selection = index.Find(source.Metadata);
            var domain = Assert.Single(
                Assert.IsType<GraphHostProofEntitySelection>(selection)
                    .DomainBindings);

            Assert.Same(source, domain.Source);
            Assert.Equal(!ownScope, domain.RequiresOwnerResolution);
            Assert.Same(
                binding.Descriptor.Sources.Single(parent => parent.Kind is GraphSourceKind.Edge),
                domain.SourceScope[^1]);

            Assert.Same(
                ownScope
                    ? source.GraphKey
                    : GraphSourceScope.OwnerRole(source)
                        .KeyBinding,
                domain.InputKey);

            Assert.All(
                domain.InputKey.Properties,
                property => Assert.True(
                    domain.Properties.ContainsKey(property.Metadata)));

            var rebound = reconstructed.Sources.Single(candidate => candidate.Path == source.Path);
            var reboundSelection = Assert.IsType<GraphHostProofEntitySelection>(
                reconstructedIndex.Find(rebound.Metadata));

            var reboundDomain = Assert.Single(reboundSelection.DomainBindings);
            Assert.Same(rebound, reboundDomain.Source);
            Assert.Equal(domain.RequiresOwnerResolution, reboundDomain.RequiresOwnerResolution);
            Assert.Equal(domain.InputKey.CanonicalType, reboundDomain.InputKey.CanonicalType);
            Assert.Equal(
                domain.InputKey.Properties.Select(property => property.Metadata),
                reboundDomain.InputKey.Properties.Select(property => property.Metadata));
        }

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Does not silently extend an edge proof to any of its configured child sources.</summary>
    [Theory]
    [MemberData(nameof(Scopes))]
    public async Task Create_ParentCoverage_DoesNotInheritAnyAuxiliarySource(
        string target,
        bool ownScope
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, ownScope, includeAuxiliary: false),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();

        // Act
        var binding = GraphBinding.Create(context, typeof(AuxiliaryGraph));
        var proof = binding.Descriptor.HostReadProofs.Single();

        // Assert
        Assert.Equal(2, proof.SourcePaths.Count);
        Assert.DoesNotContain(
            binding.Descriptor.Sources.Where(source => GraphSourceScope.IsAuxiliary(source.Kind)),
            source => proof.SourcePaths.Contains(source.Path, StringComparer.Ordinal));

        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
