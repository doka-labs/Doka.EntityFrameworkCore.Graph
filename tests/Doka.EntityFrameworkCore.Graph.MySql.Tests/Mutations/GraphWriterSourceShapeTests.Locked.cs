namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphWriterSourceShapeTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Pins unqualified current-read candidates whose normal dependency aliases remain stale.</summary>
    [Theory]
    [MemberData(nameof(DependencyCases))]
    public async Task Locked_SplitAndOwnedCurrentReadCandidates_AreUnqualifiedWithStaleDependencyAliases(
        string target,
        bool owned,
        bool enabledAfter
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var shape = owned
            ? ShapeProfile.Owned
            : ShapeProfile.Split;

        await using var fixture = await WriterReadBasisFixture.CreateAsync(_servers, target, cancellationToken);
        await InitializeShapeAsync(fixture, shape, cancellationToken);
        await using var host = CreateShape(fixture, shape);
        await using var audit = fixture.CreateContext();
        await WriterReadBasisFixture.OpenOwnedSessionAsync(audit, WriterSnapshotProfile.Default, cancellationToken);
        var profile = await OpenShapeSessionAsync(host, audit, null, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var before = await ReadFactsAsync(host, audit, cancellationToken);
        var old = await SharedProjection(
                host
                    .Set<SharedOwner>()
                    .AsNoTracking())
            .SingleAsync(cancellationToken);

        await using (var writer = CreateShape(fixture, shape))
        {
            var row = await writer
                .Set<SharedOwner>()
                .Include(value => value.Detail)
                .SingleAsync(cancellationToken);

            row.Detail.Enabled = enabledAfter;
            row.Detail.Version = 2;
            row.Detail.Payload = "detail-after";
            await writer.SaveChangesAsync(cancellationToken);
        }

        var detail = host.Model.FindEntityType(typeof(SharedOwner))!.FindNavigation(nameof(SharedOwner.Detail))!
            .TargetEntityType;

        var oracle = await ReadDetailOracleAsync(fixture, shape, detail, audit, cancellationToken);
        await using var waiter = CreateShape(fixture, shape);
        ShapeRead? current = null;
        ShapeRead? admitted = null;
        using var observation = fixture.Probe.Observe();

        // Act
        var error = await Record.ExceptionAsync(async () =>
        {
            var source = Locked(
                host.Set<SharedOwner>(),
                host,
                host.Model.FindEntityType(typeof(SharedOwner))!,
                7,
                s_primaryId);

            admitted = await SharedProjection(source.Where(row => row.Detail.Enabled))
                .SingleOrDefaultAsync(cancellationToken);

            // WHY: The unchanged-enabled case uses only its admitted query before the protection probe.
            // The disabled case separately diagnoses data; that read's lock is not attributed to rejection alone.
            current = enabledAfter
                ? admitted
                : await SharedProjection(source)
                    .SingleOrDefaultAsync(cancellationToken);
        });

        var after = await ReadFactsAsync(host, audit, cancellationToken);
        var protection = await FinishWithProtectionAsync(
            host,
            waiter,
            audit,
            transaction,
            detail,
            "Payload",
            101,
            error is null,
            cancellationToken);

        await RestoreShapeSessionAsync(host, audit, profile, cancellationToken);
        Evidence(
            "hierarchy unqualified current-read candidate " + shape + "/enabledAfter=" + enabledAfter,
            before,
            after,
            old,
            new
            {
                admitted,
                current,
                oracle,
            },
            error,
            protection,
            fixture,
            audit);

        // Assert
        Assert.Null(error);
        Assert.Equal(new ShapeRead(101, 7, s_primaryId, true, 1, "detail-before"), old);
        Assert.Equal(
            enabledAfter
                ? "True|2|detail-after"
                : "False|2|detail-after",
            oracle);

        Assert.Equal(new ShapeRead(101, 7, s_primaryId, true, 1, "detail-before"), admitted);
        Assert.Equal(new ShapeRead(101, 7, s_primaryId, true, 1, "detail-before"), current);
        AssertSession(before, after);

        if (owned)
        {
            AssertUnprotectedCandidate(protection);
        }
        else
        {
            AssertProtection(protection, "WriterSplitRows");
        }

        _output.WriteLine(
            "Unqualified writer basis: the normal dependency alias reads old participation/data. "
            + "Physical protection does not make that alias current; a sound current/dependency route is required.");

        AssertClean(fixture, host, audit);
    }
}
