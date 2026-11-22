namespace Doka.Graph.Consumer.Tests;

/// <summary>Exercises SCIM membership through public Graph APIs from an assembly without friend access.</summary>
public sealed class ScimMembershipConsumerTests
{
    private static readonly string[] s_expectedScimMembershipConsumer1 = ["A", "B"];
    private static readonly string[] s_expectedScimMembershipConsumer2 = ["A", "B", "C", "D"];
    private static readonly bool[] s_expectedScimMembershipConsumer3 = [true, true, false, false];
    private static readonly string[] s_expectedScimMembershipConsumer4 = ["B", "C"];
    private static readonly string[] s_expectedScimMembershipConsumer5 = ["C", "D"];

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

            var targets = MariaDbTarget.Selected();

            // WHY: Keep the selected IReadOnlyList indexed while expanding its targets into theory cases in selection
            // order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                var target = targets[index];

                result.Add(target.Alias);
            }

            return result;
        }
    }

    /// <summary>Separates direct and transitive views while terminating cycles and preserving opaque IDs.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task ToListAsync_Direct_DefaultAndExplicitTransitiveViewsAreNativeComposable(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await SeedAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var service = new ScimMembershipService(context);
        var query = service
            .TransitiveGroups(DirectoryId, UserKey)
            .OrderBy(row => row.Value);

        // Act
        var direct = await service
            .DirectGroups(DirectoryId, UserKey)
            .OrderBy(row => row.Value)
            .ToListAsync(cancellationToken);

        var transitive = await query.ToListAsync(cancellationToken);
        var page = await query.ToPageAsync(new GraphPageRequest.Offset(1, 2, IncludeCount: true), cancellationToken);
        var devices = await service
            .TransitiveGroups(
                DirectoryId,
                new ScimResourceKey(ScimResourceKinds.Device, "device:opaque"))
            .ToListAsync(cancellationToken);

        var applications = await service
            .DirectGroups(
                DirectoryId,
                new ScimResourceKey(ScimResourceKinds.EndpointApp, "app:opaque"))
            .ToListAsync(cancellationToken);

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
    public async Task ChangeAsync_AlternativePath_SurvivesAndOnlyChangedGroupIsJournaled(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await SeedAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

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
            cancellationToken: cancellationToken);

        var groups = await service
            .TransitiveGroups(DirectoryId, UserKey)
            .OrderBy(row => row.Value)
            .ToListAsync(cancellationToken);

        var journal = await context
            .Journal
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var revision = await context
            .Resources
            .Where(row => row.DirectoryId == DirectoryId && row.Id == UserKey.Id)
            .Select(row => row.Revision)
            .SingleAsync(cancellationToken);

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
    public async Task ChangeAsync_LastPathRemoval_FansOutUserRevisionAndJournal(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await SeedAsync(database, cancellationToken, alternativePath: false);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var service = new ScimMembershipService(context);

        // Act
        await service.ChangeAsync(
            DirectoryId,
            Group("A"),
            "C",
            false,
            Guid.NewGuid(),
            beforeSave: null,
            cancellationToken: cancellationToken);

        var groups = await service
            .TransitiveGroups(DirectoryId, UserKey)
            .OrderBy(row => row.Value)
            .ToListAsync(cancellationToken);

        var journal = await context
            .Journal
            .AsNoTracking()
            .OrderBy(row => row.ResourceKind)
            .ThenBy(row => row.ResourceId)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(s_expectedScimMembershipConsumer1, groups.Select(row => row.Value));
        Assert.Equal(new[] { UserKey.Id, "C" }, journal.Select(row => row.ResourceId));
        Assert.All(journal, row => Assert.Equal(2L, row.Revision));
    }

    /// <summary>Updates the groups representation on directness changes with an empty reachability delta.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task ChangeAsync_DirectMembershipPrecedence_ChangesWithoutLosingIndirectMembership(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await SeedAsync(database, cancellationToken, directC: true);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var service = new ScimMembershipService(context);

        // Act
        await service.ChangeAsync(
            DirectoryId,
            UserKey,
            "C",
            false,
            Guid.NewGuid(),
            beforeSave: null,
            cancellationToken: cancellationToken);

        var groups = await service
            .TransitiveGroups(DirectoryId, UserKey)
            .ToListAsync(cancellationToken);

        var journal = await context
            .Journal
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        // Assert
        Assert.False(
            Assert.Single(groups, row => row.Value == "C")
                .IsDirect);

        Assert.Equal(4, groups.Count);
        Assert.Equal(2, journal.Count);
        Assert.Contains(journal, row => row.ResourceKind == ScimResourceKinds.User && row.ResourceId == UserKey.Id);
        Assert.Contains(journal, row => row is { ResourceKind: ScimResourceKinds.Group, ResourceId: "C" });
    }

    /// <summary>Idempotent membership additions leave revisions and the publication journal unchanged.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task ChangeAsync_ExistingMembership_IsANoopForHostRepresentations(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await SeedAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var service = new ScimMembershipService(context);

        // Act
        var receipt = await service.ChangeAsync(
            DirectoryId,
            UserKey,
            "A",
            true,
            Guid.NewGuid(),
            beforeSave: null,
            cancellationToken: cancellationToken);

        var journalCount = await context.Journal.LongCountAsync(cancellationToken);
        var revisions = await context
            .Resources
            .Select(row => row.Revision)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.False(receipt.HasDirectChanges);
        Assert.Equal(0L, journalCount);
        Assert.All(revisions, revision => Assert.Equal(1L, revision));
    }

    /// <summary>Restores membership, adjacency, revisions and journal after a saved Host change fails.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task ChangeAsync_FailedPublication_RollsBackSavedHostChangesAndMembership(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await SeedAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var service = new ScimMembershipService(context);
        var failure = new InvalidOperationException("Host publication failed.");

        // Act
        var actual = await Record.ExceptionAsync(() => service.ChangeAsync(
            DirectoryId,
            UserKey,
            "C",
            true,
            Guid.NewGuid(),
            async callbackCancellationToken =>
            {
                // WHY: ChangeAsync awaits this Host callback and save completion before the context is disposed.
                // ReSharper disable once AccessToDisposedClosure
                await context.SaveGraphHostChangesAsync(

                    // ReSharper disable once AccessToDisposedClosure
                    context.SaveChangesAsync,
                    callbackCancellationToken);

                throw failure;
            },
            cancellationToken));

        context.ChangeTracker.Clear();
        var groups = await service
            .DirectGroups(DirectoryId, UserKey)
            .OrderBy(row => row.Value)
            .ToListAsync(cancellationToken);

        var journalCount = await context.Journal.LongCountAsync(cancellationToken);
        var revisions = await context
            .Resources
            .Select(row => row.Revision)
            .ToListAsync(cancellationToken);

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
    public async Task ToListAsync_DirectoryScopeAndOpaqueCaseExactIds_ArePreserved(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await SeedAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        var other = Guid.Parse("d40b46ad-7e38-46df-9ad3-cf7f185e21a7");
        var otherText = other.ToString("D");
        await context.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO Directories (Id,Tenant,Source,IsActive)
            VALUES ({otherText},{"another tenant"},{"another source"},{true})
            """,
            cancellationToken);

        await context.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO Resources (DirectoryId,Kind,Id,DisplayName,Revision)
            VALUES ({otherText},{UserKey.Kind},{UserKey.Id},{"Other user"},{1L}),
                   ({otherText},{ScimResourceKinds.Group},{"Z"},{"Other group"},{1L})
            """,
            cancellationToken);

        await context.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO Memberships (DirectoryId,SubjectKind,SubjectId,GroupId)
            VALUES ({otherText},{UserKey.Kind},{UserKey.Id},{"Z"})
            """,
            cancellationToken);

        var currentText = DirectoryId.ToString("D");
        await context.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO Resources (DirectoryId,Kind,Id,DisplayName,Revision)
            VALUES ({currentText},{UserKey.Kind},{UserKey.Id + " "},{"Trailing space"},{1L}),
                   ({currentText},{UserKey.Kind},{UserKey.Id.ToUpperInvariant()},{"Case distinct"},{1L})
            """,
            cancellationToken);

        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var maintenance = context
            .Graph<ScimMembershipGraph>()
            .InGraph(DirectoryId)
            .Maintenance();

        await maintenance.InitializePrivateProofsAsync(cancellationToken);
        await context
            .Graph<ScimMembershipGraph>()
            .InGraph(DirectoryId)
            .Maintenance()
            .RebuildAsync(cancellationToken);

        var otherGraph = context
            .Graph<ScimMembershipGraph>()
            .InGraph(other);

        await otherGraph
            .Maintenance()
            .InitializePrivateProofsAsync(cancellationToken);

        await otherGraph
            .Maintenance()
            .RebuildAsync(cancellationToken);

        var service = new ScimMembershipService(context);

        // Act
        var original = await service
            .DirectGroups(DirectoryId, UserKey)
            .OrderBy(row => row.Value)
            .ToListAsync(cancellationToken);

        var isolated = await service
            .TransitiveGroups(other, UserKey)
            .ToListAsync(cancellationToken);

        var trailing = await service
            .TransitiveGroups(
                DirectoryId,
                new ScimResourceKey(UserKey.Kind, UserKey.Id + " "))
            .ToListAsync(cancellationToken);

        var differentCase = await service
            .TransitiveGroups(
                DirectoryId,
                new ScimResourceKey(UserKey.Kind, UserKey.Id.ToUpperInvariant()))
            .ToListAsync(cancellationToken);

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
    public async Task DetachUsingHostAsync_HostResource_DetachPreservesUnrelatedHostRows(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await SeedAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = context
            .Graph<ScimMembershipGraph>()
            .InGraph(DirectoryId)
            .Structural();

        var writer = graph.Mutations();
        var version = await writer
            .Node(UserKey)
            .ReadVersionAsync(cancellationToken);

        var imported = writer.ImportNodeVersion(version.Export());

        // Act
        await writer
            .Node(UserKey)
            .IfVersion(imported)
            .DetachUsingHostAsync(
                async callbackCancellationToken =>
                {
                    var resource = await context.Resources.SingleAsync(
                        row => row.DirectoryId == DirectoryId
                            && row.Kind == UserKey.Kind
                            && row.Id == UserKey.Id,
                        callbackCancellationToken);

                    context.Resources.Remove(resource);
                    await context.SaveGraphHostChangesAsync(context.SaveChangesAsync, callbackCancellationToken);
                },
                cancellationToken);

        var present = await graph.ContainsNodeAsync(UserKey, cancellationToken);
        var incident = await graph
            .Edges
            .Where(edge => edge.Source.Kind == UserKey.Kind
                && edge.Source.Id == UserKey.Id)
            .LongCountAsync(cancellationToken);

        var hostRows = await context.Resources.CountAsync(cancellationToken);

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
    public async Task EndUsingHostAsync_HostInstance_EndRetainsBusinessHistory(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await SeedAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var writer = context
            .Graph<ScimMembershipGraph>()
            .InGraph(DirectoryId)
            .Structural()
            .Mutations();

        var version = await writer.Instance.ReadVersionAsync(cancellationToken);
        var imported = writer.ImportInstanceVersion(version.Export());

        // Act
        await writer
            .Instance
            .IfVersion(imported)
            .EndUsingHostAsync(
                async callbackCancellationToken =>
                {
                    var directory =
                        await context.Directories.SingleAsync(row => row.Id == DirectoryId, callbackCancellationToken);

                    directory.IsActive = false;
                    await context.SaveGraphHostChangesAsync(context.SaveChangesAsync, callbackCancellationToken);
                },
                cancellationToken);

        var active = await context
            .Directories
            .Select(row => row.IsActive)
            .SingleAsync(cancellationToken);

        var resources = await context.Resources.CountAsync(cancellationToken);
        var memberships = await context.Memberships.CountAsync(cancellationToken);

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
        CancellationToken cancellationToken,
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
            cancellationToken);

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

        foreach (var key in resources)
        {
            await context.Database.ExecuteSqlInterpolatedAsync(
                $"""
                INSERT INTO Resources (DirectoryId,Kind,Id,DisplayName,Revision)
                VALUES ({directory},{key.Kind},{key.Id},{"Display " + key.Id},{1L})
                """,
                cancellationToken);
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

        // WHY: Read the indexed membership list in seed order while awaiting each native insert.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < memberships.Count; index++)
        {
            var edge = memberships[index];
            await context.Database.ExecuteSqlInterpolatedAsync(
                $"""
                INSERT INTO Memberships (DirectoryId,SubjectKind,SubjectId,GroupId)
                VALUES ({directory},{edge.Subject.Kind},{edge.Subject.Id},{edge.Group})
                """,
                cancellationToken);
        }

        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var maintenance = context
            .Graph<ScimMembershipGraph>()
            .InGraph(DirectoryId)
            .Maintenance();

        await maintenance.InitializePrivateProofsAsync(cancellationToken);
        await maintenance.RebuildAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}
