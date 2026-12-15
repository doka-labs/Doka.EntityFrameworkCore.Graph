namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphWriterSourceShapeTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Resolves canonical Guid and physical long together under complete scope and EF filters.</summary>
    [Theory]
    [MemberData(nameof(RootCases))]
    public async Task SingleOrDefaultAsync_ScopedPrincipal_ReturnsCurrentCanonicalAndPhysicalIdentityTogether(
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

        await WriteSentinelAsync(host, cancellationToken);
        var before = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);
        var old = await OrdinaryPrincipal(host, named, 7, s_primaryId)
            .SingleAsync(cancellationToken);

        await using (var writer = fixture.CreateContext())
        {
            if (named)
            {
                await writer
                    .NamedNodes()
                    .Where(row => row.StorageId == 101)
                    .ExecuteUpdateAsync(
                        update => update
                            .SetProperty(row => row.Version, 2)
                            .SetProperty(row => row.Payload, "after"),
                        cancellationToken);
            }
            else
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
        }

        await using var waiter = fixture.CreateContext();
        await using var audit = fixture.CreateContext();
        await WriterReadBasisFixture.OpenOwnedSessionAsync(audit, WriterSnapshotProfile.Default, cancellationToken);
        WriterReadRow? current = null;
        using var observation = fixture.Probe.Observe();

        // Act
        var error = await Record.ExceptionAsync(async () => current =
            await CurrentPrincipal(host, named, 7, s_primaryId)
                .SingleOrDefaultAsync(cancellationToken));

        var sibling = await CurrentPrincipal(host, named, 8, s_primaryId)
            .SingleOrDefaultAsync(cancellationToken);

        var absent = await CurrentPrincipal(host, named, 9, s_primaryId)
            .SingleOrDefaultAsync(cancellationToken);

        var original = await host
            .Edges
            .AsNoTracking()
            .Where(row => row.StorageId == 201)
            .Select(row => new OriginalRead(row.GraphId, row.PublicId, row.FromStorageId, row.ToStorageId))
            .SingleAsync(cancellationToken);

        var after = await WriterReadBasisFixture.ReadSessionAsync(host, cancellationToken);
        var ownSentinel = await ReadSentinelAsync(host, audit, cancellationToken);
        var externalSentinel = await fixture.ReadFreshSentinelAsync(1, cancellationToken);
        var protection = await FinishWithProtectionAsync(
            host,
            waiter,
            audit,
            transaction,
            WriterReadBasisFixture.NodeMetadata(waiter, named),
            "Payload",
            101,
            error is null,
            cancellationToken);

        await WriterReadBasisFixture.RestoreOwnedSessionAsync(host, profile, cancellationToken);
        Evidence(
            "scoped principal "
            + (named
                ? "named"
                : "typed"),
            before,
            after,
            old,
            new
            {
                current,
                original,
            },
            error,
            protection,
            fixture,
            audit);

        // Assert
        Assert.Null(error);
        Assert.Equal(ScopedPrincipalRow(101, 7, 1, "before"), old);
        Assert.Equal(ScopedPrincipalRow(101, 7, 2, "after"), current);
        Assert.Equal(ScopedPrincipalRow(801, 8, 1, "other-scope"), sibling);
        Assert.Null(absent);
        Assert.Equal(new OriginalRead(7, new Guid("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"), 101, 102), original);
        Assert.Equal("shape-host-pending", ownSentinel);
        Assert.Equal("committed-before", externalSentinel);
        AssertSession(before, after);
        AssertProtection(
            protection,
            named
                ? "WriterNamedNodes"
                : "WriterNodes");

        AssertPrincipalForeignKeys(host);
        AssertMappedParameters(fixture.Probe.Commands, host, named);
        AssertClean(fixture, host, audit);
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Preserves every composite scope component and the host's converted Guid facets.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task SingleOrDefaultAsync_ConvertedGuidAndCompositeScope_KeepNativeIdentityAndFacets(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await WriterReadBasisFixture.CreateAsync(_servers, target, cancellationToken);
        await InitializeShapeAsync(fixture, ShapeProfile.Converted, cancellationToken);
        await using var host = CreateShape(fixture, ShapeProfile.Converted);
        await using var audit = fixture.CreateContext();
        await WriterReadBasisFixture.OpenOwnedSessionAsync(audit, WriterSnapshotProfile.Default, cancellationToken);
        var profile = await OpenShapeSessionAsync(host, audit, null, cancellationToken);
        var facets = await ReadColumnAsync(host, audit, "WriterConvertedNodes", "PublicId", cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var before = await ReadFactsAsync(host, audit, cancellationToken);
        var old = await host
            .Set<ConvertedNode>()
            .AsNoTracking()
            .Where(row => row.StorageId == 101)
            .Select(row => new ShapeRead(
                row.StorageId,
                row.GraphId,
                row.PublicId,
                row.Enabled,
                row.Version,
                row.Payload))
            .SingleAsync(cancellationToken);

        await using (var writer = CreateShape(fixture, ShapeProfile.Converted))
        {
            await writer
                .Set<ConvertedNode>()
                .Where(row => row.StorageId == 101)
                .ExecuteUpdateAsync(
                    update => update
                        .SetProperty(row => row.Version, 2)
                        .SetProperty(row => row.Payload, "after"),
                    cancellationToken);
        }

        await using var waiter = CreateShape(fixture, ShapeProfile.Converted);
        var entity = host.Model.FindEntityType(typeof(ConvertedNode))!;
        ShapeRead? current = null;
        using var observation = fixture.Probe.Observe();

        // Act
        var error = await Record.ExceptionAsync(async () => current = await ConvertedRoot(host, 1, 7)
            .SingleOrDefaultAsync(cancellationToken));

        var sibling = await ConvertedRoot(host, 1, 8)
            .SingleOrDefaultAsync(cancellationToken);

        var wrongTenant = await ConvertedRoot(host, 2, 7)
            .SingleOrDefaultAsync(cancellationToken);

        host.TenantId = 2;
        var ownTenant = await ConvertedRoot(host, 2, 7)
            .SingleOrDefaultAsync(cancellationToken);

        var after = await ReadFactsAsync(host, audit, cancellationToken);
        var protection = await FinishWithProtectionAsync(
            host,
            waiter,
            audit,
            transaction,
            entity,
            "Payload",
            101,
            error is null,
            cancellationToken);

        await RestoreShapeSessionAsync(host, audit, profile, cancellationToken);
        Evidence(
            "scoped principal converted composite " + facets,
            before,
            after,
            old,
            new
            {
                current,
                sibling,
                wrongTenant,
                ownTenant,
            },
            error,
            protection,
            fixture,
            audit);

        var guid = entity.FindProperty("PublicId")!;
        await using var parameterCommand = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        var expectedParameter = guid
            .GetRelationalTypeMapping()
            .CreateParameter(parameterCommand, "node", s_primaryId, false);

        var nodeParameters = fixture
            .Probe
            .Commands
            .SelectMany(command => command.Parameters)
            .Where(parameter => parameter.Name.TrimStart('@') == "node")
            .ToArray();

        // Assert
        Assert.Null(error);
        Assert.Equal(new ShapeRead(101, 7, s_primaryId, true, 1, "before"), old);
        Assert.Equal(new ShapeRead(101, 7, s_primaryId, true, 2, "after"), current);
        Assert.Equal(new ShapeRead(801, 8, s_primaryId, true, 1, "other-scope"), sibling);
        Assert.Null(wrongTenant);
        Assert.Equal(new ShapeRead(201, 7, s_primaryId, true, 1, "other-tenant"), ownTenant);
        Assert.Equal("char(36)|ascii|ascii_bin|NO", facets);
        AssertConvertedGuid(guid);
        AssertConvertedNodeParameters(nodeParameters, expectedParameter);
        AssertConvertedEdgeForeignKeys(host.Model.FindEntityType(typeof(ConvertedEdge))!);
        AssertSession(before, after);
        AssertProtection(protection, "WriterConvertedNodes");
        AssertClean(fixture, host, audit);
    }

    private static void AssertConvertedGuid(
        IProperty guid
    )
    {
        Assert.Equal(typeof(Guid), guid.ClrType);
        Assert.Equal(
            typeof(string),
            guid.GetTypeMapping()
                .Converter!.ProviderClrType);

        Assert.Equal(36, guid.GetMaxLength());
    }

    private static void AssertConvertedNodeParameters(
        NativeParameterObservation[] nodeParameters,
        DbParameter expectedParameter
    )
    {
        Assert.NotEmpty(nodeParameters);

        // WHY: Native column width and parameter Size are distinct; this host mapping uses Size=0.
        Assert.All(
            nodeParameters,
            parameter =>
            {
                Assert.Equal(DbType.StringFixedLength, parameter.DbType);
                Assert.Equal("String", parameter.NativeType);
                Assert.Equal(expectedParameter.Size, parameter.Size);
                Assert.Equal(expectedParameter.Precision, parameter.Precision);
                Assert.Equal(expectedParameter.Scale, parameter.Scale);
                Assert.Equal("11111111-1111-1111-1111-111111111111", parameter.Value);
            });
    }

    private static void AssertConvertedEdgeForeignKeys(
        IEntityType edge
    )
    {
        Assert.All(
            edge.GetForeignKeys(),
            foreignKey =>
            {
                Assert.Equal(
                    s_expectedStringTenantIdGraphIdStorageId,
                    foreignKey.PrincipalKey.Properties.Select(property => property.Name));

                Assert.Equal(
                    s_expectedStringTenantIdGraphId,
                    foreignKey
                        .Properties
                        .Take(2)
                        .Select(property => property.Name));
            });

        Assert.Equal(
            s_expectedStringTenantIdGraphIdFromStorageIdTenantIdGraphIdToStorageId,
            edge
                .GetForeignKeys()
                .Select(foreignKey => string.Join(",", foreignKey.Properties.Select(property => property.Name)))
                .Order(StringComparer.Ordinal));
    }

    private static WriterReadRow ScopedPrincipalRow(
        long storageId,
        long graph,
        long version,
        string payload
    ) => new(
        storageId,
        graph,
        s_primaryId,
        1,
        true,
        false,
        version,
        payload);
}
