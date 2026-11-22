namespace Doka.Graph.Providers.Tests;

/// <summary>Runs the published SCIM mapping and service through public Graph APIs on portable engines.</summary>
public sealed class ProviderScimConsumerTests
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

    /// <summary>Preserves direct precedence, cycles, native composition and exact page counts.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ToListAsync_PublicScimViews_PreserveCompositionAndDirectPrecedence(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = Context(database);
        await using var transaction =
            await host.Database.BeginTransactionAsync(database.Target.ReadIsolation, cancellationToken);

        var service = new ScimMembershipService(host);

        // Act
        var direct = await service
            .DirectGroups(DirectoryId, Subject)
            .OrderBy(row => row.Value)
            .ToListAsync(cancellationToken);

        var reached = await service
            .TransitiveGroups(DirectoryId, Subject)
            .OrderBy(row => row.Value)
            .ToListAsync(cancellationToken);

        var page = await service
            .TransitiveGroups(DirectoryId, Subject)
            .OrderBy(row => row.Value)
            .ToPageAsync(new GraphPageRequest.Offset(1, 2, IncludeCount: true), cancellationToken);

        // Assert
        Assert.Equal(s_expectedProviderScimConsumer1, direct.Select(row => row.Value));
        Assert.All(direct, row => Assert.True(row.IsDirect));
        Assert.Equal(s_expectedProviderScimConsumer2, reached.Select(row => row.Value));
        Assert.Equal(s_expectedProviderScimConsumer3, reached.Select(row => row.IsDirect));
        Assert.Equal(s_expectedProviderScimConsumer4, page.Items.Select(row => row.Value));
        Assert.Equal(4L, page.TotalCount);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>An alternative membership path avoids false resource revocation and revision changes.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ChangeAsync_PublicScim_ChangePreservesAlternativePathAndExactHostRevision(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = Context(database);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var service = new ScimMembershipService(host);
        var operation = Guid.NewGuid();

        // Act
        var receipt = await service.ChangeAsync(
            DirectoryId,
            Group("A"),
            "C",
            false,
            operation,
            beforeSave: null,
            cancellationToken: cancellationToken);

        var reached = await service
            .TransitiveGroups(DirectoryId, Subject)
            .OrderBy(row => row.Value)
            .ToListAsync(cancellationToken);

        var journal = await host
            .Journal
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var revision = await host
            .Resources
            .Where(row => row.DirectoryId == DirectoryId && row.Id == Subject.Id)
            .Select(row => row.Revision)
            .SingleAsync(cancellationToken);

        // Assert
        Assert.True(receipt.HasDirectChanges);
        Assert.Equal(s_expectedProviderScimConsumer2, reached.Select(row => row.Value));
        var entry = Assert.Single(journal);
        Assert.Equal("C", entry.ResourceId);
        Assert.Equal(operation, entry.OperationId);
        Assert.Equal(2L, entry.Revision);
        Assert.Equal(1L, revision);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>Removing the final path publishes exactly the affected User and Group representations.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ChangeAsync_PublicScimLastPath_ChangePublishesNetDeltaAndHostSave(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken, alternativePath: false);
        await using var host = Context(database);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var service = new ScimMembershipService(host);

        // Act
        await service.ChangeAsync(
            DirectoryId,
            Group("A"),
            "C",
            false,
            Guid.NewGuid(),
            beforeSave: null,
            cancellationToken: cancellationToken);

        var reached = await service
            .TransitiveGroups(DirectoryId, Subject)
            .OrderBy(row => row.Value)
            .ToListAsync(cancellationToken);

        var journal = await host
            .Journal
            .AsNoTracking()
            .OrderBy(row => row.ResourceKind)
            .ThenBy(row => row.ResourceId)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(s_expectedProviderScimConsumer1, reached.Select(row => row.Value));
        Assert.Equal(new[] { Subject.Id, "C" }, journal.Select(row => row.ResourceId));
        Assert.All(journal, row => Assert.Equal(2L, row.Revision));
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>An idempotent addition preserves representation revisions and journal entries.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ChangeAsync_PublicScimExistingMembership_PreservesNoop(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = Context(database);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var service = new ScimMembershipService(host);

        // Act
        var receipt = await service.ChangeAsync(
            DirectoryId,
            Subject,
            "A",
            true,
            Guid.NewGuid(),
            beforeSave: null,
            cancellationToken: cancellationToken);

        var journal = await host.Journal.LongCountAsync(cancellationToken);
        var revisions = await host
            .Resources
            .Select(row => row.Revision)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.False(receipt.HasDirectChanges);
        Assert.Equal(0L, journal);
        Assert.All(revisions, revision => Assert.Equal(1L, revision));
    }

    /// <summary>A failure after Host persistence restores membership, derived state and publication data.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ChangeAsync_PublicScimFailedHostPublication_RollsBackTheEntireGroup(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = Context(database);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var service = new ScimMembershipService(host);
        var expected = new InvalidOperationException("SCIM publication failed after Host persistence.");

        // Act
        var failure = await Record.ExceptionAsync(() => service.ChangeAsync(
            DirectoryId,
            Subject,
            "C",
            true,
            Guid.NewGuid(),
            async callbackCancellationToken =>
            {
                // WHY: ChangeAsync awaits this save hook and the mutation group before the captured Host is disposed.
                // ReSharper disable once AccessToDisposedClosure
                await host.SaveGraphHostChangesAsync(

                    // ReSharper disable once AccessToDisposedClosure
                    host.SaveChangesAsync,
                    callbackCancellationToken);

                throw expected;
            },
            cancellationToken));

        host.ChangeTracker.Clear();
        var direct = await service
            .DirectGroups(DirectoryId, Subject)
            .OrderBy(row => row.Value)
            .ToListAsync(cancellationToken);

        var journal = await host.Journal.LongCountAsync(cancellationToken);
        var revisions = await host
            .Resources
            .Select(row => row.Revision)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Same(expected, failure);
        Assert.Equal(s_expectedProviderScimConsumer1, direct.Select(row => row.Value));
        Assert.Equal(0L, journal);
        Assert.All(revisions, revision => Assert.Equal(1L, revision));
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>Converted directory keys and case/trailing-space distinct opaque IDs remain independent.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ToListAsync_PublicScimScopeAndOpaqueIdentifiers_PreserveNativeEquality(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken, includeIndependentSubjects: true);
        await using var host = Context(database);
        await using var transaction =
            await host.Database.BeginTransactionAsync(database.Target.ReadIsolation, cancellationToken);

        var service = new ScimMembershipService(host);

        // Act
        var original = await service
            .DirectGroups(DirectoryId, Subject)
            .OrderBy(row => row.Value)
            .ToListAsync(cancellationToken);

        var trailing = await service
            .TransitiveGroups(
                DirectoryId,
                new ScimResourceKey(Subject.Kind, Subject.Id + " "))
            .ToListAsync(cancellationToken);

        var upper = await service
            .TransitiveGroups(
                DirectoryId,
                new ScimResourceKey(Subject.Kind, Subject.Id.ToUpperInvariant()))
            .ToListAsync(cancellationToken);

        var foreign = await service
            .DirectGroups(s_otherDirectoryId, Subject)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(s_expectedProviderScimConsumer1, original.Select(row => row.Value));
        Assert.Empty(trailing);
        Assert.Empty(upper);
        Assert.Equal(
            "Z",
            Assert.Single(foreign)
                .Value);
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

            var originals = new List<(ScimResourceKey Subject, string Group)>
            {
                (Subject, "A"),
                (Subject, "B"),
                (Group("A"), "C"),
                (Group("C"), "D"),
                (Group("D"), "C"),
            };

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

            if (includeIndependentSubjects)
            {
                AddResource(host, DirectoryId, new ScimResourceKey(Subject.Kind, Subject.Id + " "));
                AddResource(host, DirectoryId, new ScimResourceKey(Subject.Kind, Subject.Id.ToUpperInvariant()));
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

            for (var index = 0; index < unrelatedMemberships; index++)
            {
                var background = new ScimResourceKey(
                    ScimResourceKinds.User,
                    "background:" + index.ToString(CultureInfo.InvariantCulture));

                AddResource(host, DirectoryId, background);
                AddMembership(host, DirectoryId, background, "D");
            }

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
