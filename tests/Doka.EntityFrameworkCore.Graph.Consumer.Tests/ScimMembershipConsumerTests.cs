namespace Doka.Graph.Consumer.Tests;

/// <summary>Exercises SCIM membership through public Graph APIs from an assembly without friend access.</summary>
public sealed class ScimMembershipConsumerTests
{
    private static readonly string[] s_expectedScimMembershipConsumer1 = new[] { "A", "B" };
    private static readonly string[] s_expectedScimMembershipConsumer2 = new[] { "A", "B", "C", "D" };
    private static readonly bool[] s_expectedScimMembershipConsumer3 = new[] { true, true, false, false };
    private static readonly string[] s_expectedScimMembershipConsumer4 = new[] { "B", "C" };
    private static readonly string[] s_expectedScimMembershipConsumer5 = new[] { "C", "D" };

    internal static readonly Guid DirectoryId = Guid.Parse("936e3415-8986-4496-b2bc-e5b6ee75727a");
    internal static readonly ScimResourceKey UserKey = new(ScimResourceKinds.User, "user:'\\opaque");
    private readonly ConsumerDatabaseFixture _fixture;

    public ScimMembershipConsumerTests(
        ConsumerDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Gets the explicitly selected pinned native database profiles.</summary>
    public static TheoryData<string> Targets
    {
        get
        {
            var result = new TheoryData<string>();

            foreach (var target in MariaDbTarget.Selected())
            {
                result.Add(target.Alias);
            }

            return result;
        }
    }

    /// <summary>Separates direct and transitive views while terminating cycles and preserving opaque IDs.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task DirectDefaultAndExplicitTransitiveViewsAreNativeComposable(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, token);
        await SeedAsync(database, token);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            token);

        var service = new ScimMembershipService(context);
        var query = service
            .TransitiveGroups(DirectoryId, UserKey)
            .OrderBy(row => row.Value);

        // Act
        var direct = await service
            .DirectGroups(DirectoryId, UserKey)
            .OrderBy(row => row.Value)
            .ToListAsync(token);

        var transitive = await query.ToListAsync(token);
        var page = await query.ToPageAsync(new GraphPageRequest.Offset(1, 2, IncludeCount: true), token);
        var devices = await service
            .TransitiveGroups(
                DirectoryId,
                new ScimResourceKey(ScimResourceKinds.Device, "device:opaque"))
            .ToListAsync(token);

        var applications = await service
            .DirectGroups(
                DirectoryId,
                new ScimResourceKey(ScimResourceKinds.EndpointApp, "app:opaque"))
            .ToListAsync(token);

        // Assert
        Assert.Equal(s_expectedScimMembershipConsumer1, direct.Select(row => row.Value));
        Assert.All(direct, row => Assert.True(row.IsDirect));
        Assert.Equal(s_expectedScimMembershipConsumer2, transitive.Select(row => row.Value));
        Assert.Equal(s_expectedScimMembershipConsumer3, transitive.Select(row => row.IsDirect));
        Assert.Equal(s_expectedScimMembershipConsumer4, page.Items.Select(row => row.Value));
        Assert.Equal(4L, page.TotalCount);
        Assert.Equal(
            s_expectedScimMembershipConsumer5,
            devices
                .Select(row => row.Value)
                .Order());

        Assert.Equal(
            "D",
            Assert.Single(applications)
                .Value);

        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    /// <summary>Removing one path preserves another path and avoids false representation revocations.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task AlternativePathSurvivesAndOnlyChangedGroupIsJournaled(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, token);
        await SeedAsync(database, token);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            token);

        var service = new ScimMembershipService(context);
        var operation = Guid.NewGuid();

        // Act
        var receipt = await service.ChangeAsync(
            DirectoryId,
            Group("A"),
            "C",
            false,
            operation,
            beforeSave: null,
            cancellationToken: token);

        var groups = await service
            .TransitiveGroups(DirectoryId, UserKey)
            .OrderBy(row => row.Value)
            .ToListAsync(token);

        var journal = await context
            .Journal
            .AsNoTracking()
            .ToListAsync(token);

        var revision = await context
            .Resources
            .Where(row => row.DirectoryId == DirectoryId && row.Id == UserKey.Id)
            .Select(row => row.Revision)
            .SingleAsync(token);

        // Assert
        Assert.True(receipt.HasDirectChanges);
        Assert.Equal(s_expectedScimMembershipConsumer2, groups.Select(row => row.Value));
        var change = Assert.Single(journal);
        Assert.Equal("C", change.ResourceId);
        Assert.Equal(ScimResourceKinds.Group, change.ResourceKind);
        Assert.Equal(operation, change.OperationId);
        Assert.Equal(2L, change.Revision);
        Assert.Equal(1L, revision);
    }

    /// <summary>Removing the last contribution updates every affected resource kind from the exact net delta.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task LastPathRemovalFansOutUserRevisionAndJournal(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, token);
        await SeedAsync(database, token, alternativePath: false);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            token);

        var service = new ScimMembershipService(context);

        // Act
        await service.ChangeAsync(
            DirectoryId,
            Group("A"),
            "C",
            false,
            Guid.NewGuid(),
            beforeSave: null,
            cancellationToken: token);

        var groups = await service
            .TransitiveGroups(DirectoryId, UserKey)
            .OrderBy(row => row.Value)
            .ToListAsync(token);

        var journal = await context
            .Journal
            .AsNoTracking()
            .OrderBy(row => row.ResourceKind)
            .ThenBy(row => row.ResourceId)
            .ToListAsync(token);

        // Assert
        Assert.Equal(s_expectedScimMembershipConsumer1, groups.Select(row => row.Value));
        Assert.Equal(new[] { UserKey.Id, "C" }, journal.Select(row => row.ResourceId));
        Assert.All(journal, row => Assert.Equal(2L, row.Revision));
    }

    /// <summary>Updates the groups representation on directness changes with an empty reachability delta.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task DirectMembershipPrecedenceChangesWithoutLosingIndirectMembership(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, token);
        await SeedAsync(database, token, directC: true);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            token);

        var service = new ScimMembershipService(context);

        // Act
        await service.ChangeAsync(
            DirectoryId,
            UserKey,
            "C",
            false,
            Guid.NewGuid(),
            beforeSave: null,
            cancellationToken: token);

        var groups = await service
            .TransitiveGroups(DirectoryId, UserKey)
            .ToListAsync(token);

        var journal = await context
            .Journal
            .AsNoTracking()
            .ToListAsync(token);

        // Assert
        Assert.False(
            Assert.Single(groups, row => row.Value == "C")
                .IsDirect);

        Assert.Equal(4, groups.Count);
        Assert.Equal(2, journal.Count);
        Assert.Contains(journal, row => row.ResourceKind == ScimResourceKinds.User && row.ResourceId == UserKey.Id);
        Assert.Contains(journal, row => row.ResourceKind == ScimResourceKinds.Group && row.ResourceId == "C");
    }

    /// <summary>Idempotent membership additions leave revisions and the publication journal unchanged.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task ExistingMembershipIsANoopForHostRepresentations(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, token);
        await SeedAsync(database, token);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            token);

        var service = new ScimMembershipService(context);

        // Act
        var receipt = await service.ChangeAsync(
            DirectoryId,
            UserKey,
            "A",
            true,
            Guid.NewGuid(),
            beforeSave: null,
            cancellationToken: token);

        var journalCount = await context.Journal.LongCountAsync(token);
        var revisions = await context
            .Resources
            .Select(row => row.Revision)
            .ToListAsync(token);

        // Assert
        Assert.False(receipt.HasDirectChanges);
        Assert.Equal(0L, journalCount);
        Assert.All(revisions, revision => Assert.Equal(1L, revision));
    }

    /// <summary>Restores membership, adjacency, revisions and journal after a saved Host change fails.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task FailedPublicationRollsBackSavedHostChangesAndMembership(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, token);
        await SeedAsync(database, token);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            token);

        var service = new ScimMembershipService(context);
        var failure = new InvalidOperationException("Host publication failed.");

        // Act
        var actual = await Record.ExceptionAsync(() => service.ChangeAsync(
            DirectoryId,
            UserKey,
            "C",
            true,
            Guid.NewGuid(),
            async cancellation =>
            {
                await context.SaveGraphHostChangesAsync(context.SaveChangesAsync, cancellation);

                throw failure;
            },
            token));

        context.ChangeTracker.Clear();
        var groups = await service
            .DirectGroups(DirectoryId, UserKey)
            .OrderBy(row => row.Value)
            .ToListAsync(token);

        var journalCount = await context.Journal.LongCountAsync(token);
        var revisions = await context
            .Resources
            .Select(row => row.Revision)
            .ToListAsync(token);

        // Assert
        Assert.Same(failure, actual);
        Assert.Equal(s_expectedScimMembershipConsumer1, groups.Select(row => row.Value));
        Assert.Equal(0L, journalCount);
        Assert.All(revisions, revision => Assert.Equal(1L, revision));
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    /// <summary>Isolates repeated wire IDs by directory and preserves case and trailing spaces.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task DirectoryScopeAndOpaqueCaseExactIdsArePreserved(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, token);
        await SeedAsync(database, token);
        await using var context = database.CreateContext();
        var other = Guid.Parse("d40b46ad-7e38-46df-9ad3-cf7f185e21a7");
        var otherText = other.ToString("D");
        await context.Database.ExecuteSqlInterpolatedAsync(
            $"""
             INSERT INTO Directories (Id,Tenant,Source,IsActive)
             VALUES ({otherText},{"another tenant"},{"another source"},{true})
             """,
            token);

        await context.Database.ExecuteSqlInterpolatedAsync(
            $"""
             INSERT INTO Resources (DirectoryId,Kind,Id,DisplayName,Revision)
             VALUES ({otherText},{UserKey.Kind},{UserKey.Id},{"Other user"},{1L}),
                    ({otherText},{ScimResourceKinds.Group},{"Z"},{"Other group"},{1L})
             """,
            token);

        await context.Database.ExecuteSqlInterpolatedAsync(
            $"""
             INSERT INTO Memberships (DirectoryId,SubjectKind,SubjectId,GroupId)
             VALUES ({otherText},{UserKey.Kind},{UserKey.Id},{"Z"})
             """,
            token);

        var currentText = DirectoryId.ToString("D");
        await context.Database.ExecuteSqlInterpolatedAsync(
            $"""
             INSERT INTO Resources (DirectoryId,Kind,Id,DisplayName,Revision)
             VALUES ({currentText},{UserKey.Kind},{UserKey.Id + " "},{"Trailing space"},{1L}),
                    ({currentText},{UserKey.Kind},{UserKey.Id.ToUpperInvariant()},{"Case distinct"},{1L})
             """,
            token);

        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            token);

        var maintenance = context
            .Graph<ScimMembershipGraph>()
            .InGraph(DirectoryId)
            .Maintenance();

        await maintenance.InitializePrivateProofsAsync(token);
        await context
            .Graph<ScimMembershipGraph>()
            .InGraph(DirectoryId)
            .Maintenance()
            .RebuildAsync(token);

        var otherGraph = context
            .Graph<ScimMembershipGraph>()
            .InGraph(other);

        await otherGraph
            .Maintenance()
            .InitializePrivateProofsAsync(token);

        await otherGraph
            .Maintenance()
            .RebuildAsync(token);

        var service = new ScimMembershipService(context);

        // Act
        var original = await service
            .DirectGroups(DirectoryId, UserKey)
            .OrderBy(row => row.Value)
            .ToListAsync(token);

        var isolated = await service
            .TransitiveGroups(other, UserKey)
            .ToListAsync(token);

        var trailing = await service
            .TransitiveGroups(
                DirectoryId,
                new ScimResourceKey(UserKey.Kind, UserKey.Id + " "))
            .ToListAsync(token);

        var differentCase = await service
            .TransitiveGroups(
                DirectoryId,
                new ScimResourceKey(UserKey.Kind, UserKey.Id.ToUpperInvariant()))
            .ToListAsync(token);

        // Assert
        Assert.Equal(s_expectedScimMembershipConsumer1, original.Select(row => row.Value));
        Assert.Equal(
            "Z",
            Assert.Single(isolated)
                .Value);

        Assert.Empty(trailing);
        Assert.Empty(differentCase);
    }

    /// <summary>Explicit Host node removal uses a public token and atomically detaches incident memberships.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task HostResourceDetachPreservesUnrelatedHostRows(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, token);
        await SeedAsync(database, token);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            token);

        var graph = context
            .Graph<ScimMembershipGraph>()
            .InGraph(DirectoryId)
            .Structural();

        var writer = graph.Mutations();
        var version = await writer
            .Node(UserKey)
            .ReadVersionAsync(token);

        var imported = writer.ImportNodeVersion(version.Export());

        // Act
        await writer
            .Node(UserKey)
            .IfVersion(imported)
            .DetachUsingHostAsync(
                async cancellation =>
                {
                    var resource = await context.Resources.SingleAsync(
                        row => row.DirectoryId == DirectoryId
                            && row.Kind == UserKey.Kind
                            && row.Id == UserKey.Id,
                        cancellation);

                    context.Resources.Remove(resource);
                    await context.SaveGraphHostChangesAsync(context.SaveChangesAsync, cancellation);
                },
                token);

        var present = await graph.ContainsNodeAsync(UserKey, token);
        var incident = await graph
            .Edges
            .Where(edge => edge.Source.Kind == UserKey.Kind
                && edge.Source.Id == UserKey.Id)
            .LongCountAsync(token);

        var hostRows = await context.Resources.CountAsync(token);

        // Assert
        Assert.False(present);
        Assert.Equal(0L, incident);
        Assert.Equal(6, hostRows);
        Assert.Equal(DirectoryId, imported.Graph.Key);
        Assert.Equal(UserKey, imported.NodeKey);
    }

    /// <summary>Ending an instance deactivates its Host lifetime without deleting retained Host resources.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task HostInstanceEndRetainsBusinessHistory(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, token);
        await SeedAsync(database, token);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            token);

        var writer = context
            .Graph<ScimMembershipGraph>()
            .InGraph(DirectoryId)
            .Structural()
            .Mutations();

        var version = await writer.Instance.ReadVersionAsync(token);
        var imported = writer.ImportInstanceVersion(version.Export());

        // Act
        await writer
            .Instance
            .IfVersion(imported)
            .EndUsingHostAsync(
                async cancellation =>
                {
                    var directory = await context.Directories.SingleAsync(row => row.Id == DirectoryId, cancellation);
                    directory.IsActive = false;
                    await context.SaveGraphHostChangesAsync(context.SaveChangesAsync, cancellation);
                },
                token);

        var active = await context
            .Directories
            .Select(row => row.IsActive)
            .SingleAsync(token);

        var resources = await context.Resources.CountAsync(token);
        var memberships = await context.Memberships.CountAsync(token);

        // Assert
        Assert.False(active);
        Assert.Equal(7, resources);
        Assert.Equal(0, memberships);
        Assert.Equal(DirectoryId, imported.Graph.Key);
    }

    private static ScimResourceKey Group(
        string id
    ) => new(ScimResourceKinds.Group, id);

    internal static async Task SeedAsync(
        ConsumerDatabase database,
        CancellationToken token,
        bool alternativePath = true,
        bool directC = false
    )
    {
        await using var context = database.CreateContext();
        var directory = DirectoryId.ToString("D");
        await context.Database.ExecuteSqlInterpolatedAsync(
            $"""
             INSERT INTO Directories (Id,Tenant,Source,IsActive)
             VALUES ({directory},{"tenant"},{"source"},{true})
             """,
            token);

        var resources = new[]
        {
            UserKey,
            Group("A"),
            Group("B"),
            Group("C"),
            Group("D"),
            new ScimResourceKey(ScimResourceKinds.Device, "device:opaque"),
            new ScimResourceKey(ScimResourceKinds.EndpointApp, "app:opaque"),
        };

        for (var index = 0; index < resources.Length; index++)
        {
            var key = resources[index];
            await context.Database.ExecuteSqlInterpolatedAsync(
                $"""
                 INSERT INTO Resources (DirectoryId,Kind,Id,DisplayName,Revision)
                 VALUES ({directory},{key.Kind},{key.Id},{"Display " + key.Id},{1L})
                 """,
                token);
        }

        var memberships = new List<(ScimResourceKey Subject, string Group)>
        {
            (UserKey, "A"),
            (UserKey, "B"),
            (Group("A"), "C"),
            (Group("C"), "D"),
            (Group("D"), "C"),
            (resources[5], "C"),
            (resources[6], "D"),
        };

        if (alternativePath)
        {
            memberships.Add((Group("B"), "C"));
        }

        if (directC)
        {
            memberships.Add((UserKey, "C"));
        }

        for (var index = 0; index < memberships.Count; index++)
        {
            var edge = memberships[index];
            await context.Database.ExecuteSqlInterpolatedAsync(
                $"""
                 INSERT INTO Memberships (DirectoryId,SubjectKind,SubjectId,GroupId)
                 VALUES ({directory},{edge.Subject.Kind},{edge.Subject.Id},{edge.Group})
                 """,
                token);
        }

        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            token);

        var maintenance = context
            .Graph<ScimMembershipGraph>()
            .InGraph(DirectoryId)
            .Maintenance();

        await maintenance.InitializePrivateProofsAsync(token);
        await maintenance.RebuildAsync(token);
        await transaction.CommitAsync(token);
    }
}
