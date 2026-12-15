namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphWriterSourceShapeTests
{
    /// <summary>Never turns excluded or missing principals into a usable physical FK.</summary>
    [Theory]
    [MemberData(nameof(RootCases))]
    public async Task Add_HiddenMissingAndNonparticipatingPrincipals_YieldNoPhysicalKey(
        string target,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await WriterReadBasisFixture.CreateAsync(_servers, target, cancellationToken);
        await using var host = fixture.CreateContext();
        var profile = await WriterReadBasisFixture.OpenOwnedSessionAsync(
            host,
            WriterSnapshotProfile.Off,
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var before = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);
        await using var waiter = fixture.CreateContext(tenant: 2);
        await using var audit = fixture.CreateContext();
        await WriterReadBasisFixture.OpenOwnedSessionAsync(audit, WriterSnapshotProfile.Default, cancellationToken);
        List<WriterReadRow?> excluded = [];
        using var observation = fixture.Probe.Observe();

        // Act
        foreach (var id in new[]
            {
                WriterReadBasisFixture.DisabledNodeId,
                WriterReadBasisFixture.DeletedNodeId,
                WriterReadBasisFixture.OtherTenantNodeId,
                Guid.Empty,
            })
        {
            excluded.Add(
                await CurrentPrincipal(host, named, 7, id)
                    .SingleOrDefaultAsync(cancellationToken));
        }

        // WHY: Tenant values change only between complete executions, not inside one query.
        host.TenantId = 2;
        var ownTenant = await CurrentPrincipal(host, named, 7, WriterReadBasisFixture.OtherTenantNodeId)
            .SingleOrDefaultAsync(cancellationToken);

        var after = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);
        var protection = await FinishWithProtectionAsync(
            host,
            waiter,
            audit,
            transaction,
            WriterReadBasisFixture.NodeMetadata(waiter, named),
            "Payload",
            105,
            true,
            cancellationToken);

        await WriterReadBasisFixture.RestoreOwnedSessionAsync(host, profile, cancellationToken);
        Evidence(
            "scoped principal excluded "
            + (named
                ? "named"
                : "typed"),
            before,
            after,
            excluded,
            ownTenant,
            null,
            protection,
            fixture,
            audit);

        // Assert
        Assert.Collection(excluded, Assert.Null, Assert.Null, Assert.Null, Assert.Null);
        Assert.Equal(
            new WriterReadRow(
                105,
                7,
                WriterReadBasisFixture.OtherTenantNodeId,
                2,
                true,
                false,
                1,
                "tenant-two-before"),
            ownTenant);

        AssertSession(before, after);
        AssertProtection(
            protection,
            named
                ? "WriterNamedNodes"
                : "WriterNodes");

        AssertPrincipalForeignKeys(host);
        AssertClean(fixture, host, audit);
    }
}
