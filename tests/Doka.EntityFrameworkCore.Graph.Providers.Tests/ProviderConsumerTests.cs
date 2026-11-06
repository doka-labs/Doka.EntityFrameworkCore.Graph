namespace Doka.Graph.Providers.Tests;

/// <summary>Runs public SCIM and routing consumers against independently selected native providers.</summary>
public sealed class ProviderConsumerTests
{
    private static readonly string[] s_expectedProviderConsumer1 = new[] { "A", "B" };
    private static readonly bool[] s_expectedProviderConsumer2 = new[] { true, false };

    private static readonly Guid s_directoryId = Guid.Parse("936e3415-8986-4496-b2bc-e5b6ee75727a");
    private static readonly ScimResourceKey s_user = new(ScimResourceKinds.User, "user:'\\opaque");

    private static readonly DateTime s_epoch = new(
        2026,
        1,
        1,
        0,
        0,
        0,
        DateTimeKind.Utc);

    private readonly ProviderDatabaseFixture _fixture;

    public ProviderConsumerTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Direct additions update the SCIM view and journal even when reachability is unchanged.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ScimServiceChangesDirectnessAndJournalsActualHostRepresentations(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, token, initializeSchema: false);
        await using var host = database.CreateContext<ScimGraphContext>(options => new ScimGraphContext(options));
        await SeedScimAsync(database, host, token);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            token);

        var service = new ScimMembershipService(host);
        var operation = Guid.NewGuid();

        // Act
        var receipt = await service.ChangeAsync(
            s_directoryId,
            s_user,
            "B",
            true,
            operation,
            beforeSave: null,
            cancellationToken: token);

        var direct = await service
            .DirectGroups(s_directoryId, s_user)
            .OrderBy(group => group.Value)
            .ToListAsync(token);

        var transitive = await service
            .TransitiveGroups(s_directoryId, s_user)
            .OrderBy(group => group.Value)
            .ToListAsync(token);

        var journal = await host
            .Journal
            .AsNoTracking()
            .ToListAsync(token);

        var revisions = await host
            .Resources
            .AsNoTracking()
            .ToDictionaryAsync(
                row => row.Id,
                row => row.Revision,
                token);

        // Assert
        Assert.True(receipt.HasDirectChanges);
        Assert.Equal(s_expectedProviderConsumer1, direct.Select(group => group.Value));
        Assert.Equal(s_expectedProviderConsumer1, transitive.Select(group => group.Value));
        Assert.All(transitive, group => Assert.True(group.IsDirect));
        Assert.Equal(
            new[] { "B", s_user.Id }.Order(StringComparer.Ordinal),
            journal
                .Select(row => row.ResourceId)
                .Order(StringComparer.Ordinal));

        Assert.All(journal, row => Assert.Equal(operation, row.OperationId));
        Assert.Equal(2L, revisions[s_user.Id]);
        Assert.Equal(2L, revisions["B"]);
        Assert.Equal(1L, revisions["A"]);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>A failing SCIM publication restores saved Host revisions, journal, membership and adjacency.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ScimServiceFailureAfterHostSaveRestoresTheCompleteConsumerOperation(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, token, initializeSchema: false);
        await using var host = database.CreateContext<ScimGraphContext>(options => new ScimGraphContext(options));
        await SeedScimAsync(database, host, token);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            token);

        var service = new ScimMembershipService(host);
        var failure = new InvalidOperationException("The consumer rejected its saved publication.");

        // Act
        var observed = await Record.ExceptionAsync(() => service.ChangeAsync(
            s_directoryId,
            s_user,
            "B",
            true,
            Guid.NewGuid(),
            async cancellation =>
            {
                await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellation);

                throw failure;
            },
            token));

        host.ChangeTracker.Clear();
        var direct = await service
            .DirectGroups(s_directoryId, s_user)
            .ToListAsync(token);

        var transitive = await service
            .TransitiveGroups(s_directoryId, s_user)
            .OrderBy(group => group.Value)
            .ToListAsync(token);

        var journalCount = await host.Journal.LongCountAsync(token);
        var revisions = await host
            .Resources
            .Select(row => row.Revision)
            .ToListAsync(token);

        var originals = await host.Memberships.LongCountAsync(token);

        // Assert
        Assert.Same(failure, observed);
        Assert.Equal(
            "A",
            Assert.Single(direct)
                .Value);

        Assert.Equal(s_expectedProviderConsumer1, transitive.Select(group => group.Value));
        Assert.Equal(s_expectedProviderConsumer2, transitive.Select(group => group.IsDirect));
        Assert.Equal(0L, journalCount);
        Assert.Equal(2L, originals);
        Assert.All(revisions, revision => Assert.Equal(1L, revision));
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>The routing service executes exact fares and timed profiles through the native adapter.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task RoutingServiceProvesCheapestAndEarliestPublicResults(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, token, initializeSchema: false);
        await using var host = database.CreateContext<RoutingGraphContext>(options => new RoutingGraphContext(options));
        await SeedRoutingAsync(database, host, token);
        await using var transaction = await host.Database.BeginTransactionAsync(database.Target.ReadIsolation, token);
        var service = new RoutingService(host);

        // Act
        var cheapest = await service.CheapestAsync(1, 4, s_epoch, token);
        var earliest = await service.EarliestAsync(
            1,
            4,
            s_epoch,
            s_epoch,
            s_epoch.AddMinutes(1),
            null,
            null,
            token);

        // Assert
        Assert.Equal(0.3m, cheapest.Path!.Cost);
        Assert.Equal(new long[] { 11, 12 }, cheapest.Path.Path.Select(step => step.Edge.Key));
        var journey = Assert.IsType<GraphJourney<long, long, long>>(earliest.Journey);
        Assert.Equal(new long[] { 11, 12 }, journey.Select(step => step.Edge.Key));
        Assert.Equal(s_epoch, journey.FirstDepartureUtc);
        Assert.Equal(s_epoch.AddSeconds(20), journey.ArrivalUtc);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>Public fare and closure mutations affect routing while retaining the original closed link.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task RoutingServiceMutatesFaresAndWithdrawsAvailabilityWithoutDeletingLinks(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, token, initializeSchema: false);
        await using var host = database.CreateContext<RoutingGraphContext>(options => new RoutingGraphContext(options));
        await SeedRoutingAsync(database, host, token);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            token);

        var service = new RoutingService(host);

        // Act
        var fare = await service.SetFareAsync(13, 0.2m, token);
        var closure = await service.CloseAsync(11, GraphWindowSet.Create([new GraphTimeWindow(null, null)]), token);
        var cheapest = await service.CheapestAsync(1, 4, s_epoch, token);
        var earliest = await service.EarliestAsync(
            1,
            4,
            s_epoch,
            s_epoch,
            s_epoch.AddMinutes(1),
            null,
            null,
            token);

        var original = await host
            .Links
            .AsNoTracking()
            .SingleAsync(link => link.Id == 11, token);

        var windows = await host.LinkWindows.CountAsync(window => window.LinkId == 11, token);

        // Assert
        Assert.Equal(GraphChangeOutcome.Changed, fare.Outcome);
        Assert.Equal(GraphChangeOutcome.Changed, closure.Outcome);
        Assert.Equal(0.2m, cheapest.Path!.Cost);
        Assert.Equal(
            13L,
            Assert.Single(cheapest.Path.Path)
                .Edge.Key);

        var journey = Assert.IsType<GraphJourney<long, long, long>>(earliest.Journey);
        Assert.Equal(
            13L,
            Assert.Single(journey)
                .Edge.Key);

        Assert.Equal(s_epoch.AddSeconds(30), journey.ArrivalUtc);
        Assert.Equal("link-11", original.Label);
        Assert.Equal(0, windows);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    private static async Task SeedScimAsync(
        ProviderDatabase database,
        ScimGraphContext host,
        CancellationToken token
    )
    {
        await host.Database.EnsureCreatedAsync(token);
        await host.Database.OpenConnectionAsync(token);

        // WHY: Bootstrap is an explicit pre-proof import, matching the existing SCIM consumer seed.
        // Maintenance subsequently establishes proof and adjacency authority over these actual rows.
        await InsertAsync(
            host,
            "Directories",
            token,
            ("Id", s_directoryId.ToString("D")),
            ("Tenant", "tenant"),
            ("Source", "source"),
            ("IsActive", true));

        foreach (var key in new[]
            {
                s_user,
                new ScimResourceKey(ScimResourceKinds.Group, "A"),
                new ScimResourceKey(ScimResourceKinds.Group, "B"),
            })
        {
            await InsertAsync(
                host,
                "Resources",
                token,
                ("DirectoryId", s_directoryId.ToString("D")),
                ("Kind", key.Kind),
                ("Id", key.Id),
                ("DisplayName", "Display " + key.Id),
                ("Revision", 1L));
        }

        await InsertAsync(
            host,
            "Memberships",
            token,
            ("DirectoryId", s_directoryId.ToString("D")),
            ("SubjectKind", s_user.Kind),
            ("SubjectId", s_user.Id),
            ("GroupId", "A"));

        await InsertAsync(
            host,
            "Memberships",
            token,
            ("DirectoryId", s_directoryId.ToString("D")),
            ("SubjectKind", ScimResourceKinds.Group),
            ("SubjectId", "A"),
            ("GroupId", "B"));

        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            token);

        var maintenance = host
            .Graph<ScimMembershipGraph>()
            .InGraph(s_directoryId)
            .Maintenance();

        await maintenance.InitializePrivateProofsAsync(token);
        await maintenance.RebuildAsync(token);
        await transaction.CommitAsync(token);
    }

    private static async Task InsertAsync(
        DbContext host,
        string table,
        CancellationToken token,
        params (string Column, object Value)[] values
    )
    {
        var sql = host.GetService<ISqlGenerationHelper>();
        await using var command = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.CommandText = "INSERT INTO "
            + sql.DelimitIdentifier(table)
            + " ("
            + string.Join(",", values.Select(value => sql.DelimitIdentifier(value.Column)))
            + ") VALUES ("
            + string.Join(",", values.Select((_, index) => "@p" + index.ToString(CultureInfo.InvariantCulture)))
            + ")";

        for (var index = 0; index < values.Length; index++)
        {
            var parameter = command.CreateParameter();
            parameter.ParameterName = "p" + index.ToString(CultureInfo.InvariantCulture);
            parameter.Value = values[index].Value;
            command.Parameters.Add(parameter);
        }

        await command.ExecuteNonQueryAsync(token);
    }

    private static async Task SeedRoutingAsync(
        ProviderDatabase database,
        RoutingGraphContext host,
        CancellationToken token
    )
    {
        await host.Database.EnsureCreatedAsync(token);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            token);

        var maintenance = host
            .Graph<RoutingGraph>()
            .InGraph(1L)
            .Structural()
            .Maintenance();

        await maintenance.RebuildAsync(token);
        await maintenance.InitializePrivateProofsAsync(token);
        var links = new[] { Link(11, 1, 2, 0.1m, 10), Link(12, 2, 4, 0.2m, 10), Link(13, 1, 4, 1m, 30) };
        host.Stops.AddRange(
            new RoutingStop
            {
                Id = 1,
                Name = "start",
            },
            new RoutingStop
            {
                Id = 2,
                Name = "change",
            },
            new RoutingStop
            {
                Id = 4,
                Name = "destination",
            });

        host.StopWindows.AddRange(
            new RoutingStopWindow { StopId = 1 },
            new RoutingStopWindow { StopId = 2 },
            new RoutingStopWindow { StopId = 4 });

        host.Links.AddRange(links);
        host.LinkWindows.AddRange(links.Select(link => new RoutingLinkWindow { LinkId = link.Id }));
        host.Sections.AddRange(
            links.Select(link => new RoutingDurationSection
            {
                LinkId = link.Id,
                Kind = GraphDurationSectionKind.Constant,
                BaseDuration = link.Duration,
                OriginUtc = s_epoch,
                ElapsedTicks = 1,
            }));

        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, token);
        await transaction.CommitAsync(token);
        host.ChangeTracker.Clear();
    }

    private static RoutingLink Link(
        long id,
        long source,
        long target,
        decimal fare,
        int seconds
    ) => new()
    {
        Id = id,
        Source = source,
        Target = target,
        Label = "link-" + id.ToString(CultureInfo.InvariantCulture),
        Cost = 1,
        Fare = fare,
        Balance = 1,
        Adjustment = 1m,
        OptionalCost = 1,
        Duration = TimeSpan.FromSeconds(seconds),
        AvailabilityRule = GraphEdgeAvailabilityRule.AtDeparture,
    };
}
