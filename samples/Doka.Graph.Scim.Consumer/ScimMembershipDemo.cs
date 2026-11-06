namespace Doka.Graph.Scim.Consumer;

/// <summary>Demonstrates direct and inherited groups, an alternative path, journaling and Host rollback.</summary>
internal static class ScimMembershipDemo
{
    internal static async Task RunAsync(
        SampleDatabase database,
        CancellationToken cancellationToken
    )
    {
        var options = new DbContextOptionsBuilder<ScimGraphContext>()
            .UseMySql(database.ConnectionString, database.Version, provider => provider.UseGraphs())
            .Options;

        var directory = Guid.NewGuid();
        var user = new ScimResourceKey(ScimResourceKinds.User, "user:alice");
        await SeedAsync(options, directory, user, cancellationToken);

        await using (var host = new ScimGraphContext(options))
        {
            await using var transaction = await host.Database.BeginTransactionAsync(
                IsolationLevel.RepeatableRead,
                cancellationToken);

            var service = new ScimMembershipService(host);
            await PrintGroupsAsync(service, directory, user, cancellationToken);
            await service.ChangeAsync(directory,
                user,
                "team:a",
                false,
                Guid.NewGuid(),
                null,
                cancellationToken);

            Console.WriteLine("Removed Alice -> Team A; Engineering remains reachable through Team B.");
            await PrintGroupsAsync(service, directory, user, cancellationToken);
            var events = await host.Journal.CountAsync(cancellationToken);
            Console.WriteLine($"Journal entries in the same transaction: {events}.");
            await transaction.RollbackAsync(CancellationToken.None);
        }

        await using var fresh = new ScimGraphContext(options);
        await using var read = await fresh.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        Console.WriteLine("After Host rollback:");
        await PrintGroupsAsync(new ScimMembershipService(fresh), directory, user, cancellationToken);
        Console.WriteLine($"Persisted journal entries: {await fresh.Journal.CountAsync(cancellationToken)}.");
        await read.CommitAsync(cancellationToken);
    }

    private static async Task SeedAsync(
        DbContextOptions<ScimGraphContext> options,
        Guid directory,
        ScimResourceKey user,
        CancellationToken cancellationToken
    )
    {
        await using var host = new ScimGraphContext(options);
        await host.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        host.Directories.Add(new ScimDirectory
        {
            Id = directory,
            Tenant = "example",
            Source = "demo",
        });

        // WHY: Publish the new instance before populating its maintained adjacency domain.
        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        var maintenance = host
            .Graph<ScimMembershipGraph>()
            .InGraph(directory)
            .Structural()
            .Maintenance();

        await maintenance.InitializePrivateProofsAsync(cancellationToken);
        await maintenance.RebuildAsync(cancellationToken);

        host.Resources.AddRange(
            Resource(directory, user.Kind, user.Id, "Alice"),
            Resource(directory, ScimResourceKinds.Group, "team:a", "Team A"),
            Resource(directory, ScimResourceKinds.Group, "team:b", "Team B"),
            Resource(directory, ScimResourceKinds.Group, "engineering", "Engineering"));

        host.Memberships.AddRange(
            Membership(directory, user.Kind, user.Id, "team:a"),
            Membership(directory, user.Kind, user.Id, "team:b"),
            Membership(directory, ScimResourceKinds.Group, "team:a", "engineering"),
            Membership(directory, ScimResourceKinds.Group, "team:b", "engineering"));

        // WHY: Populate the initialized domain through the same coordinated save used by later Host edits.
        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);

        // WHY: The initial generated Host rows now have their permanent keys for complete proof initialization.
        await maintenance.InitializePrivateProofsAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private static async Task PrintGroupsAsync(
        ScimMembershipService service,
        Guid directory,
        ScimResourceKey user,
        CancellationToken cancellationToken
    )
    {
        var direct = await service
            .DirectGroups(directory, user)
            .OrderBy(group => group.Value)
            .ToListAsync(cancellationToken);

        var inherited = await service
            .TransitiveGroups(directory, user)
            .OrderBy(group => group.Value)
            .ToListAsync(cancellationToken);

        Console.WriteLine("Direct groups: " + string.Join(", ", direct.Select(group => group.Display)));
        Console.WriteLine("All groups: "
            + string.Join(", ",
                inherited.Select(group =>
                    group.Display
                    + (group.IsDirect
                        ? " (direct)"
                        : " (inherited)"))));
    }

    private static ScimResource Resource(
        Guid directory,
        byte kind,
        string id,
        string display
    ) =>
        new()
        {
            DirectoryId = directory,
            Kind = kind,
            Id = id,
            DisplayName = display,
        };

    private static ScimMembership Membership(
        Guid directory,
        byte kind,
        string subject,
        string group
    ) =>
        new()
        {
            DirectoryId = directory,
            SubjectKind = kind,
            SubjectId = subject,
            GroupId = group,
        };
}
