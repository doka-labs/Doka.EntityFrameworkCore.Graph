namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostAuxiliaryProofTests
{
    /// <summary>Rejects a reconstructed child whose actual parent chain or canonical owner role was lost.</summary>
    [Theory]
    [MemberData(nameof(BrokenOwners))]
    public async Task Constructor_ReconstructedAuxiliaryCoverage_CannotReplaceItsDeclaredParent(
        string target,
        string fault
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, ownScope: false, includeAuxiliary: true),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        var descriptor = GraphBinding.Create(context, typeof(AuxiliaryGraph))
            .Descriptor;

        var source = descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Window);
        var parentPath = fault switch
        {
            "missing" => "not-an-actual-owner",
            "cycle" => source.Path,
            "owner-role" => source.OwnerPath,
            _ => throw new InvalidOperationException("The ownership fixture is unknown."),
        };

        var role = GraphSourceScope.OwnerRole(source);
        var roles = fault is "owner-role"
            ? source
                .Roles
                .Where(candidate => !ReferenceEquals(candidate, role))
                .ToArray()
            : source.Roles;

        var changed = new GraphSourceDescriptor(
            source.Path,
            source.Metadata,
            source.Kind,
            source.GraphOwned,
            parentPath,
            source.GraphKey,
            source.Key,
            source.SourceKey,
            source.TargetKey,
            source.EdgeKind,
            source.Order,
            roles,
            source.PrivateProofs,
            source.CreationProperties);

        var sources = descriptor
            .Sources
            .Select(candidate => ReferenceEquals(candidate, source)
                ? changed
                : candidate)
            .ToArray();

        // Act
        var failure = Record.Exception(() =>
        {
            _ = new GraphModelDescriptor(
                descriptor.AccessType,
                descriptor.Identity,
                descriptor.Rules,
                descriptor.GraphKeyType,
                descriptor.NodeKeyType,
                descriptor.EdgeKeyType,
                descriptor.FixedInstanceKey,
                sources,
                descriptor.PrivateInstanceProofs,
                descriptor.NativeFacts,
                descriptor.TimePolicy,
                descriptor.TimeConverter,
                descriptor.HasOpaqueTimeConverter,
                descriptor.IntegrityObligations,
                descriptor.Adjacency,
                descriptor.HostReadProofs,
                descriptor.StorageShape,
                descriptor.StorageChecks);
        });

        // Assert
        Assert.Equal(
            GraphMappingFailureReason.InvalidManifest,
            Assert.IsType<GraphMappingException>(failure)
                .Reason);

        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
