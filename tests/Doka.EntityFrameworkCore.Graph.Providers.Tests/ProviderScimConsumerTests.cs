namespace Doka.Graph.Providers.Tests;

/// <summary>Runs the published SCIM mapping and service through public Graph APIs on portable engines.</summary>
public sealed partial class ProviderScimConsumerTests
{
    private static readonly string[] s_expectedProviderScimConsumer1 = ["A", "B"];
    private static readonly string[] s_expectedProviderScimConsumer2 = ["A", "B", "C", "D"];
    private static readonly bool[] s_expectedProviderScimConsumer3 = [true, true, false, false];
    private static readonly string[] s_expectedProviderScimConsumer4 = ["B", "C"];

    internal static readonly Guid DirectoryId = Guid.Parse("936e3415-8986-4496-b2bc-e5b6ee75727a");
    internal static readonly ScimResourceKey Subject = new(ScimResourceKinds.User, "user:'\\opaque");

    private static readonly Guid s_otherDirectoryId = Guid.Parse("d40b46ad-7e38-46df-9ad3-cf7f185e21a7");
    private readonly ProviderDatabaseFixture _fixture;

    public ProviderScimConsumerTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    private static ScimResourceKey Group(
        string id
    ) => new(ScimResourceKinds.Group, id);

    internal static ScimGraphContext Context(
        ProviderDatabase database,
        DbConnection? connection = null
    ) => database.CreateContext<ScimGraphContext>(
        options => new ScimGraphContext(options),
        sharedConnection: connection);

    private Task<ProviderDatabase> CreateAsync(
        string target,
        CancellationToken cancellationToken,
        bool alternativePath = true,
        bool includeIndependentSubjects = false
    ) => CreateSeededAsync(_fixture, target, cancellationToken, alternativePath, includeIndependentSubjects);

    /// <summary>Seeds the actual example once for semantic and native-footprint consumer cases.</summary>
    internal static async Task<ProviderDatabase> CreateSeededAsync(
        ProviderDatabaseFixture fixture,
        string target,
        CancellationToken cancellationToken,
        bool alternativePath = true,
        bool includeIndependentSubjects = false,
        int unrelatedMemberships = 0
    )
    {
        var database = await fixture.CreateAsync(target, cancellationToken, initializeSchema: false);

        try
        {
            await using var host = Context(database);
            await host.Database.EnsureCreatedAsync(cancellationToken);
            AddExampleDirectory(host, alternativePath);

            if (includeIndependentSubjects)
            {
                AddIndependentSubjects(host, target);
            }

            AddUnrelatedMemberships(host, unrelatedMemberships);

            await using var transaction = await host.Database.BeginTransactionAsync(
                ProviderTarget.MutationIsolation,
                cancellationToken);

            // WHY: The public example selects Host proofs and adjacency. Its first Host save
            // must use the same coordinated contract as later saves, including new-instance birth.
            await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
            host.ChangeTracker.Clear();
            await InitializeAsync(host, DirectoryId, cancellationToken);

            if (includeIndependentSubjects)
            {
                await InitializeAsync(host, s_otherDirectoryId, cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);

            return database;
        }
        catch
        {
            await database.DisposeAsync();

            throw;
        }
    }

    /// <summary>Adds the example directory, its subject and groups, and the cyclic original memberships.</summary>
    private static void AddExampleDirectory(
        ScimGraphContext host,
        bool alternativePath
    )
    {
        host.Directories.Add(
            new ScimDirectory
            {
                Id = DirectoryId,
                Tenant = "tenant",
                Source = "source",
            });

        var resources = new[]
        {
            Subject,
            Group("A"),
            Group("B"),
            Group("C"),
            Group("D"),
        };

        foreach (var resource in resources)
        {
            AddResource(host, DirectoryId, resource);
        }

        List<(ScimResourceKey Subject, string Group)> originals =
        [
            (Subject, "A"),
            (Subject, "B"),
            (Group("A"), "C"),
            (Group("C"), "D"),
            (Group("D"), "C"),
        ];

        if (alternativePath)
        {
            originals.Add((Group("B"), "C"));
        }

        // WHY: Read the indexed original memberships in seed order without changing their representation.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < originals.Count; index++)
        {
            var original = originals[index];
            AddMembership(host, DirectoryId, original.Subject, original.Group);
        }
    }

    /// <summary>Adds subject identities that differ only by padding, case or directory.</summary>
    private static void AddIndependentSubjects(
        ScimGraphContext host,
        string target
    )
    {
        // WHY: SQL Server equality ignores trailing spaces even under a binary collation (measured on SQL
        // Server 2025: the primary key rejects the padded variant as a duplicate), so that identity is the
        // original subject there.
        if (!ProviderTarget.Resolve(target)
            .IsSqlServer)
        {
            AddResource(host, DirectoryId, Subject with { Id = Subject.Id + " " });
        }

        AddResource(host, DirectoryId, Subject with { Id = Subject.Id.ToUpperInvariant() });
        host.Directories.Add(
            new ScimDirectory
            {
                Id = s_otherDirectoryId,
                Tenant = "other tenant",
                Source = "other source",
            });

        AddResource(host, s_otherDirectoryId, Subject);
        AddResource(host, s_otherDirectoryId, Group("Z"));
        AddMembership(host, s_otherDirectoryId, Subject, "Z");
    }

    private static void AddUnrelatedMemberships(
        ScimGraphContext host,
        int unrelatedMemberships
    )
    {
        for (var index = 0; index < unrelatedMemberships; index++)
        {
            var background = new ScimResourceKey(
                ScimResourceKinds.User,
                "background:" + index.ToString(CultureInfo.InvariantCulture));

            AddResource(host, DirectoryId, background);
            AddMembership(host, DirectoryId, background, "D");
        }
    }

    private static void AddResource(
        ScimGraphContext host,
        Guid directory,
        ScimResourceKey key
    ) => host.Resources.Add(
        new ScimResource
        {
            DirectoryId = directory,
            Kind = key.Kind,
            Id = key.Id,
            DisplayName = "Display " + key.Id,
        });

    private static void AddMembership(
        ScimGraphContext host,
        Guid directory,
        ScimResourceKey subject,
        string group
    ) => host.Memberships.Add(
        new ScimMembership
        {
            DirectoryId = directory,
            SubjectKind = subject.Kind,
            SubjectId = subject.Id,
            GroupId = group,
        });

    private static async Task InitializeAsync(
        ScimGraphContext host,
        Guid directory,
        CancellationToken cancellationToken
    )
    {
        var maintenance = host
            .Graph<ScimMembershipGraph>()
            .InGraph(directory)
            .Maintenance();

        await maintenance.InitializePrivateProofsAsync(cancellationToken);
        await maintenance.RebuildAsync(cancellationToken);
    }
}
