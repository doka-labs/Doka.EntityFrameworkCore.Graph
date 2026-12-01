namespace Doka.Graph.Providers.Tests;

/// <summary>Runs public SCIM and routing consumers against independently selected native providers.</summary>
public sealed partial class ProviderConsumerTests
{
    private static readonly string[] s_expectedProviderConsumer1 = ["A", "B"];
    private static readonly bool[] s_expectedProviderConsumer2 = [true, false];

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

    private static async Task SeedScimAsync(
        ScimGraphContext host,
        CancellationToken cancellationToken
    )
    {
        await host.Database.EnsureCreatedAsync(cancellationToken);
        await host.Database.OpenConnectionAsync(cancellationToken);

        // WHY: Bootstrap is an explicit pre-proof import, matching the existing SCIM consumer seed.
        // Maintenance subsequently establishes proof and adjacency authority over these actual rows.
        await InsertAsync(
            host,
            "Directories",
            cancellationToken,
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
                cancellationToken,
                ("DirectoryId", s_directoryId.ToString("D")),
                ("Kind", key.Kind),
                ("Id", key.Id),
                ("DisplayName", "Display " + key.Id),
                ("Revision", 1L));
        }

        await InsertAsync(
            host,
            "Memberships",
            cancellationToken,
            ("DirectoryId", s_directoryId.ToString("D")),
            ("SubjectKind", s_user.Kind),
            ("SubjectId", s_user.Id),
            ("GroupId", "A"));

        await InsertAsync(
            host,
            "Memberships",
            cancellationToken,
            ("DirectoryId", s_directoryId.ToString("D")),
            ("SubjectKind", ScimResourceKinds.Group),
            ("SubjectId", "A"),
            ("GroupId", "B"));

        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var maintenance = host
            .Graph<ScimMembershipGraph>()
            .InGraph(s_directoryId)
            .Maintenance();

        await maintenance.InitializePrivateProofsAsync(cancellationToken);
        await maintenance.RebuildAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private static async Task InsertAsync(
        DbContext host,
        string table,
        CancellationToken cancellationToken,
        params (string Column, object Value)[] values
    )
    {
        var sql = host.GetService<ISqlGenerationHelper>();
        await using var command = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.CommandText = $$"""
            INSERT INTO {{sql.DelimitIdentifier(table)}} ({{
                string.Join(",", values.Select(value => sql.DelimitIdentifier(value.Column)))
            }})
            VALUES ({{
                string.Join(",", values.Select((_, index) => "@p" + index.ToString(CultureInfo.InvariantCulture)))
            }})
            """;

        for (var index = 0; index < values.Length; index++)
        {
            var parameter = command.CreateParameter();
            parameter.ParameterName = "p" + index.ToString(CultureInfo.InvariantCulture);
            parameter.Value = values[index].Value;
            command.Parameters.Add(parameter);
        }

        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task SeedRoutingAsync(
        RoutingGraphContext host,
        CancellationToken cancellationToken
    )
    {
        await host.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var maintenance = host
            .Graph<RoutingGraph>()
            .InGraph(1L)
            .Structural()
            .Maintenance();

        await maintenance.RebuildAsync(cancellationToken);
        await maintenance.InitializePrivateProofsAsync(cancellationToken);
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

        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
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
