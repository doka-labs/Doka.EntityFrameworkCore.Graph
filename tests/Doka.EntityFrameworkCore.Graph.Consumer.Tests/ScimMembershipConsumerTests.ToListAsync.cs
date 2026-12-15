namespace Doka.Graph.Consumer.Tests;

public sealed partial class ScimMembershipConsumerTests
{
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
            .TransitiveGroups(DirectoryId, new ScimResourceKey(ScimResourceKinds.Device, "device:opaque"))
            .ToListAsync(cancellationToken);

        var applications = await service
            .DirectGroups(DirectoryId, new ScimResourceKey(ScimResourceKinds.EndpointApp, "app:opaque"))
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

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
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
            .TransitiveGroups(DirectoryId, UserKey with { Id = UserKey.Id + " " })
            .ToListAsync(cancellationToken);

        var differentCase = await service
            .TransitiveGroups(DirectoryId, UserKey with { Id = UserKey.Id.ToUpperInvariant() })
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
}
