namespace Doka.Graph.Scim.Consumer;

/// <summary>
/// Demonstrates direct and inherited groups, an alternative path, journaling, Host rollback and a guarded tracked save.
/// </summary>
public static class ScimMembershipDemo
{
    internal static Task RunAsync(
        SampleDatabase database,
        TextWriter output,
        CancellationToken cancellationToken
    ) => RunAsync(database.ConnectionString, database.Version, output, cancellationToken);

    /// <summary>
    /// Runs the same membership demonstration used by the console entry in an isolated caller-owned schema.
    /// </summary>
    /// <param name="connectionString">The connection to an empty schema owned by the caller.</param>
    /// <param name="version">The qualified native server version.</param>
    /// <param name="output">The borrowed destination for demonstrated membership and journal results.</param>
    /// <param name="cancellationToken">The signal for ordinary demonstration work.</param>
    /// <returns>Completion after the rollback and fresh-context verification have executed.</returns>
    public static async Task RunAsync(
        string connectionString,
        MySqlServerVersion version,
        TextWriter output,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(output);
        cancellationToken.ThrowIfCancellationRequested();
        var options = new DbContextOptionsBuilder<ScimGraphContext>().UseMySql(
                connectionString,
                version,
                provider => provider.UseGraphs())
            .Options;

        var directory = Guid.NewGuid();
        var user = new ScimResourceKey(ScimResourceKinds.User, "user:alice");
        await SeedAsync(options, directory, user, cancellationToken);

        // WHY: Keep the journal mutation, Host rollback, and fresh-context observation in their visible order;
        // separate run-state owners would obscure the transaction boundaries demonstrated by this sample.
        await using (var host = new ScimGraphContext(options))
        {
            await using var transaction = await host.Database.BeginTransactionAsync(
                host
                    .Graph<ScimMembershipGraph>()
                    .InGraph(directory)
                    .Mutations()
                    .RequiredIsolation,
                cancellationToken);

            var service = new ScimMembershipService(host);
            await PrintGroupsAsync(service, directory, user, output, cancellationToken);
            await service.ChangeAsync(
                directory,
                user,
                "team:a",
                false,
                Guid.NewGuid(),
                null,
                cancellationToken);

            await output.WriteLineAsync(
                "Removed Alice -> Team A; Engineering remains reachable through Team B.".AsMemory(),
                cancellationToken);

            await PrintGroupsAsync(service, directory, user, output, cancellationToken);
            var events = await host.Journal.CountAsync(cancellationToken);
            await output.WriteLineAsync(
                $"Journal entries in the same transaction: {events}.".AsMemory(),
                cancellationToken);

            await transaction.RollbackAsync(CancellationToken.None);
        }

        await using var fresh = new ScimGraphContext(options);
        await using var read = await fresh.Database.BeginTransactionAsync(
            fresh
                .Graph<ScimMembershipGraph>()
                .InGraph(directory)
                .Mutations()
                .RequiredIsolation,
            cancellationToken);

        await output.WriteLineAsync("After Host rollback:".AsMemory(), cancellationToken);
        await PrintGroupsAsync(new ScimMembershipService(fresh), directory, user, output, cancellationToken);
        await output.WriteLineAsync(
            $"Persisted journal entries: {await fresh.Journal.CountAsync(cancellationToken)}.".AsMemory(),
            cancellationToken);

        await read.CommitAsync(cancellationToken);
        await RunTrackedAsync(connectionString, version, directory, user, output, cancellationToken);
    }

    // WHY: The second way saves the membership as a tracked row. The guard of the context approves exactly that row,
    // so the following save with an unapproved change fails before its first command.
    private static async Task RunTrackedAsync(
        string connectionString,
        MySqlServerVersion version,
        Guid directory,
        ScimResourceKey user,
        TextWriter output,
        CancellationToken cancellationToken
    )
    {
        var guard = new ScimWriteSetGuard();
        var options = new DbContextOptionsBuilder<ScimGraphContext>()
            .UseMySql(connectionString, version, provider => provider.UseGraphs())
            .AddInterceptors(guard)
            .Options;

        await using var host = new ScimGraphContext(options);
        await using var transaction = await host.Database.BeginTransactionAsync(
            host
                .Graph<ScimMembershipGraph>()
                .InGraph(directory)
                .Mutations()
                .RequiredIsolation,
            cancellationToken);

        var service = new ScimTrackedMembershipService(host, guard);
        await output.WriteLineAsync("Tracked save with a write-set guard:".AsMemory(), cancellationToken);
        await service.SaveAsync(directory, user, "team:a", false, Guid.NewGuid(), cancellationToken);
        await output.WriteLineAsync(
            "Removed Alice -> Team A; Engineering remains reachable through Team B.".AsMemory(),
            cancellationToken);

        await PrintGroupsAsync(new ScimMembershipService(host), directory, user, output, cancellationToken);
        await output.WriteLineAsync(
            $"Journal entries in the same transaction: {await host.Journal.CountAsync(cancellationToken)}.".AsMemory(),
            cancellationToken);

        var teamB = await host.Resources.SingleAsync(
            resource => resource.DirectoryId == directory && resource.Id == "team:b",
            cancellationToken);

        teamB.DisplayName = "Renamed outside the write set";

        try
        {
            await service.SaveAsync(directory, user, "team:a", true, Guid.NewGuid(), cancellationToken);
        }
        catch (InvalidOperationException rejection)
        {
            await output.WriteLineAsync($"Rejected: {rejection.Message}".AsMemory(), cancellationToken);
        }

        await transaction.RollbackAsync(CancellationToken.None);
    }

    private static async Task SeedAsync(
        DbContextOptions<ScimGraphContext> options,
        Guid directory,
        ScimResourceKey user,
        CancellationToken cancellationToken
    )
    {
        // WHY: One seed context owns the instance, adjacency initialization, and coordinated population transaction.
        // Keep that ownership explicit instead of adding per-phase state objects for the fixed demonstration data.
        await using var host = new ScimGraphContext(options);
        await host.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            host
                .Graph<ScimMembershipGraph>()
                .InGraph(directory)
                .Mutations()
                .RequiredIsolation,
            cancellationToken);

        host.Directories.Add(
            new ScimDirectory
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
        // WHY: The coordinated save also initializes the private proofs of the new resources and memberships.
        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private static async Task PrintGroupsAsync(
        ScimMembershipService service,
        Guid directory,
        ScimResourceKey user,
        TextWriter output,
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

        await output.WriteLineAsync(
            ("Direct groups: " + string.Join(", ", direct.Select(group => group.Display))).AsMemory(),
            cancellationToken);

        await output.WriteLineAsync(
            ("All groups: "
                + string.Join(
                    ", ",
                    inherited.Select(group => group.Display
                        + (group.IsDirect
                            ? " (direct)"
                            : " (inherited)")))).AsMemory(),
            cancellationToken);
    }

    private static ScimResource Resource(
        Guid directory,
        byte kind,
        string id,
        string display
    ) => new()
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
    ) => new()
    {
        DirectoryId = directory,
        SubjectKind = kind,
        SubjectId = subject,
        GroupId = group,
    };
}
