namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphWriterSourceShapeTests
{
    /// <summary>Executes actual TPH base/derived roots with discriminator and normal filters.</summary>
    [Theory]
    [MemberData(nameof(RootCases))]
    public async Task SingleOrDefaultAsync_TphRoots_KeepCurrentDerivedPayloadDiscriminatorAndFilters(
        string target,
        bool derivedRoot
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await WriterReadBasisFixture.CreateAsync(_servers, target, cancellationToken);
        await InitializeShapeAsync(fixture, ShapeProfile.Tph, cancellationToken);
        await using var host = CreateShape(fixture, ShapeProfile.Tph);
        await using var audit = fixture.CreateContext();
        await WriterReadBasisFixture.OpenOwnedSessionAsync(audit, WriterSnapshotProfile.Default, cancellationToken);
        var profile = await OpenShapeSessionAsync(host, audit, null, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var before = await ReadFactsAsync(host, audit, cancellationToken);
        var old = await MemberShapeReads(host)
            .SingleAsync(cancellationToken);

        await using (var writer = CreateShape(fixture, ShapeProfile.Tph))
        {
            await writer
                .Set<MemberNode>()
                .Where(row => row.StorageId == 101)
                .ExecuteUpdateAsync(
                    update => update
                        .SetProperty(row => row.Version, 2)
                        .SetProperty(row => row.MemberNote, "member-after"),
                    cancellationToken);
        }

        await using var waiter = CreateShape(fixture, ShapeProfile.Tph);
        ShapeRead? current = null;
        using var observation = fixture.Probe.Observe();

        // Act
        var error = await Record.ExceptionAsync(async () => current = await TphRoot(host, derivedRoot, s_primaryId)
            .SingleOrDefaultAsync(cancellationToken));

        var wrongSubtype = await TphRoot(host, derivedRoot, WriterReadBasisFixture.SecondaryNodeId)
            .SingleOrDefaultAsync(cancellationToken);

        var disabled = await TphRoot(host, derivedRoot, WriterReadBasisFixture.DisabledNodeId)
            .SingleOrDefaultAsync(cancellationToken);

        var deleted = await TphRoot(host, derivedRoot, WriterReadBasisFixture.DeletedNodeId)
            .SingleOrDefaultAsync(cancellationToken);

        var wrongTenant = await TphRoot(host, derivedRoot, WriterReadBasisFixture.OtherTenantNodeId)
            .SingleOrDefaultAsync(cancellationToken);

        var after = await ReadFactsAsync(host, audit, cancellationToken);
        var protection = await FinishWithProtectionAsync(
            host,
            waiter,
            audit,
            transaction,
            host.Model.FindEntityType(typeof(MemberNode))!,
            "MemberNote",
            101,
            error is null,
            cancellationToken);

        await RestoreShapeSessionAsync(host, audit, profile, cancellationToken);
        Evidence(
            "hierarchy TPH "
            + (derivedRoot
                ? "derived"
                : "base-OfType"),
            before,
            after,
            old,
            current,
            error,
            protection,
            fixture,
            audit);

        // Assert
        Assert.Null(error);
        Assert.Equal(new ShapeRead(101, 7, s_primaryId, true, 1, "member-before"), old);
        Assert.Equal(new ShapeRead(101, 7, s_primaryId, true, 2, "member-after"), current);
        Assert.Null(wrongSubtype);
        Assert.Null(disabled);
        Assert.Null(deleted);
        Assert.Null(wrongTenant);
        Assert.NotNull(host.Model.FindEntityType(typeof(MemberNode))!.FindDiscriminatorProperty());
        Assert.Contains(
            fixture.Probe.Commands,
            command => command.Sql.Contains("`Kind`", StringComparison.Ordinal)
                && command.Sql.Contains("member", StringComparison.Ordinal));

        AssertSession(before, after);
        AssertProtection(protection, "WriterHierarchyRows");
        AssertClean(fixture, host, audit);
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Pins unqualified TEMPTABLE reads and strict physical/MERGE/UNDEFINED controls.</summary>
    [Theory]
    [MemberData(nameof(ViewCases))]
    public async Task SingleOrDefaultAsync_ViewAlgorithmsPinUnqualifiedTemptableAndStrictCurrentProtection_Controls(
        string target,
        string algorithm,
        bool disableDerivedMerge
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await WriterReadBasisFixture.CreateAsync(_servers, target, cancellationToken);
        await using var host = CreateShape(fixture, ShapeProfile.Views);
        await using var audit = fixture.CreateContext();
        await WriterReadBasisFixture.OpenOwnedSessionAsync(audit, WriterSnapshotProfile.Default, cancellationToken);
        await CreateViewsAsync(host, cancellationToken);
        var profile = await OpenShapeSessionAsync(
            host,
            audit,
            disableDerivedMerge
                ? false
                : null,
            cancellationToken);

        var name = ViewEntityName(algorithm);
        var entity = host.Model.FindEntityType(name)!;
        var actualAlgorithm = algorithm == "Physical"
            ? "Physical"
            : await ReadViewAlgorithmAsync(host, audit, entity.GetViewName()!, cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await WriteSentinelAsync(host, cancellationToken);
        var before = await ReadFactsAsync(host, audit, cancellationToken);
        var old = await ViewProjection(
                host
                    .Set<ViewRow>(name)
                    .AsNoTracking()
                    .Where(row => row.GraphId == 7 && row.PublicId == s_primaryId && row.Enabled))
            .SingleAsync(cancellationToken);

        await using (var writer = fixture.CreateContext())
        {
            await writer
                .Nodes
                .Where(row => row.StorageId == 101)
                .ExecuteUpdateAsync(
                    update => update
                        .SetProperty(row => row.Version, 2)
                        .SetProperty(row => row.Payload, "after"),
                    cancellationToken);
        }

        var oracle = await fixture.ReadFreshNodeAsync(7, s_primaryId, cancellationToken);
        await using var waiter = fixture.CreateContext();
        ShapeRead? current = null;
        using var observation = fixture.Probe.Observe();

        // Act
        var error = await Record.ExceptionAsync(async () => current = await ViewProjection(
                Locked(host.Set<ViewRow>(name), host, entity, 7, s_primaryId)
                    .Where(row => row.Enabled))
            .SingleOrDefaultAsync(cancellationToken));

        var after = await ReadFactsAsync(host, audit, cancellationToken);
        var ownSentinel = await ReadSentinelAsync(host, audit, cancellationToken);
        var externalSentinel = await fixture.ReadFreshSentinelAsync(1, cancellationToken);
        var protection = await FinishWithProtectionAsync(
            host,
            waiter,
            audit,
            transaction,
            WriterReadBasisFixture.NodeMetadata(waiter),
            "Payload",
            101,
            error is null,
            cancellationToken);

        await RestoreShapeSessionAsync(host, audit, profile, cancellationToken);
        Evidence(
            ViewEvidenceLabel(algorithm, actualAlgorithm, disableDerivedMerge),
            before,
            after,
            old,
            new
            {
                current,
                oracle,
            },
            error,
            protection,
            fixture,
            audit);

        // Assert
        Assert.Equal(algorithm, actualAlgorithm);
        Assert.Null(error);
        Assert.Equal(new ShapeRead(101, 7, s_primaryId, true, 1, "before"), old);
        Assert.Equal(
            algorithm == "TEMPTABLE"
                ? new ShapeRead(101, 7, s_primaryId, true, 1, "before")
                : new ShapeRead(101, 7, s_primaryId, true, 2, "after"),
            current);

        Assert.Equal(ScopedPrincipalRow(101, 7, 2, "after"), oracle);

        Assert.Equal("shape-host-pending", ownSentinel);
        Assert.Equal("committed-before", externalSentinel);
        Assert.Equal(
            disableDerivedMerge
                ? "off"
                : OptimizerValue(profile.Original.OptimizerSwitch, "derived_merge"),
            OptimizerValue(profile.Applied.OptimizerSwitch, "derived_merge"));

        AssertSession(before, after);

        if (algorithm == "TEMPTABLE")
        {
            AssertUnprotectedCandidate(protection);
            _output.WriteLine(
                "Unqualified writer basis: TEMPTABLE returns the old row and leaves its base row "
                + "unprotected. A separately proved current/physical protection route remains required.");
        }
        else
        {
            AssertProtection(protection, "WriterNodes");
        }

        AssertClean(fixture, host, audit);
    }

    private static IQueryable<ShapeRead> MemberShapeReads(
        DbContext host
    ) => host
        .Set<MemberNode>()
        .AsNoTracking()
        .Where(row => row.StorageId == 101)
        .Select(row => new ShapeRead(
            row.StorageId,
            row.GraphId,
            row.PublicId,
            row.Enabled,
            row.Version,
            row.MemberNote));

    private static string ViewEvidenceLabel(
        string algorithm,
        string actualAlgorithm,
        bool disableDerivedMerge
    ) => "view algorithm "
        + (algorithm == "TEMPTABLE"
            ? "unqualified current-read candidate "
            : "strict control ")
        + algorithm
        + "/stored="
        + actualAlgorithm
        + "/derivedOff="
        + disableDerivedMerge;
}
