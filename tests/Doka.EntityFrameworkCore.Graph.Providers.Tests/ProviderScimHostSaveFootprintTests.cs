namespace Doka.Graph.Providers.Tests;

/// <summary>Measures local coordinated Host writes using the actual SCIM proof and compact-adjacency mapping.</summary>
public sealed class ProviderScimHostSaveFootprintTests
{
    private static readonly string[] s_expectedProviderScimHostSaveFootprint1 = new[] { "A", "B", "D" };
    private readonly ProviderDatabaseFixture _fixture;
    private readonly ITestOutputHelper _output;

    public ProviderScimHostSaveFootprintTests(
        ProviderDatabaseFixture fixture,
        ITestOutputHelper output
    )
    {
        _fixture = fixture;
        _output = output;
    }

    /// <summary>Unrelated members do not increase native work for the same local add, no-op or rollback.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task LocalSCIMHostChangeUsesPopulationIndependentNativeWork(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var small = await ProviderScimConsumerTests.CreateSeededAsync(
            _fixture,
            target,
            token,
            unrelatedMemberships: 8);

        await using var large = await ProviderScimConsumerTests.CreateSeededAsync(
            _fixture,
            target,
            token,
            unrelatedMemberships: 40);

        await using var smallProbe = await ProviderNativeCommandProbe.OpenAsync(small, token);
        await using var largeProbe = await ProviderNativeCommandProbe.OpenAsync(large, token);
        await using var smallHost = ProviderScimConsumerTests.Context(small, smallProbe.Connection);
        await using var largeHost = ProviderScimConsumerTests.Context(large, largeProbe.Connection);
        await using var smallTransaction = await smallHost.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            token);

        await using var largeTransaction = await largeHost.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            token);

        var smallOriginal = await OriginalAsync(smallHost, "A", token);
        var largeOriginal = await OriginalAsync(largeHost, "A", token);
        var expected = new InvalidOperationException("SCIM local Host callback failed after persistence.");

        // Act
        var smallResult = await ChangeAsync(smallHost, smallProbe, expected, token);
        var largeResult = await ChangeAsync(largeHost, largeProbe, expected, token);
        var smallGroups = await GroupsAsync(smallHost, token);
        var largeGroups = await GroupsAsync(largeHost, token);
        var smallPersisted = await OriginalAsync(smallHost, "D", token);
        var largePersisted = await OriginalAsync(largeHost, "D", token);
        var smallUnchanged = await OriginalAsync(smallHost, "A", token);
        var largeUnchanged = await OriginalAsync(largeHost, "A", token);

        _output.WriteLine(
            "SCIM_HOST_SAVE_FOOTPRINT "
            + JsonSerializer.Serialize(
                new
                {
                    Target = target,
                    Mapping = "published ScimMembershipGraph: composite opaque keys, private proofs, compact nodes",
                    SmallBackgroundMemberships = 8,
                    LargeBackgroundMemberships = 40,
                    Small = smallResult,
                    Large = largeResult,
                    Boundary = "actual shared-connection native executions for a local coordinated Host write; "
                        + "no explicit whole-graph reachability delta, setup, "
                        + "verification reads or hardware timing gate",
                }));

        // Assert
        AssertResult(smallResult);
        AssertResult(largeResult);
        Assert.Equal(smallResult.Add.Starts, largeResult.Add.Starts);
        Assert.Equal(smallResult.Noop.Starts, largeResult.Noop.Starts);
        Assert.Equal(smallResult.RemovalRollback.Starts, largeResult.RemovalRollback.Starts);
        Assert.Equal(s_expectedProviderScimHostSaveFootprint1, smallGroups);
        Assert.Equal(smallGroups, largeGroups);
        AssertOriginal(smallPersisted, "D");
        AssertOriginal(largePersisted, "D");
        Assert.Equal(smallResult.AddedStorageId, smallPersisted.StorageId);
        Assert.Equal(largeResult.AddedStorageId, largePersisted.StorageId);
        AssertOriginal(smallUnchanged, "A");
        AssertOriginal(largeUnchanged, "A");
        Assert.Equal(smallOriginal.StorageId, smallUnchanged.StorageId);
        Assert.Equal(largeOriginal.StorageId, largeUnchanged.StorageId);
        Assert.Same(smallTransaction, smallHost.Database.CurrentTransaction);
        Assert.Same(largeTransaction, largeHost.Database.CurrentTransaction);
        Assert.Empty(smallHost.ChangeTracker.Entries());
        Assert.Empty(largeHost.ChangeTracker.Entries());
    }

    private static Task<ScimMembership> OriginalAsync(
        ScimGraphContext host,
        string group,
        CancellationToken token
    ) => host
        .Memberships
        .AsNoTracking()
        .SingleAsync(
            row => row.DirectoryId == ProviderScimConsumerTests.DirectoryId
                && row.SubjectKind == ProviderScimConsumerTests.Subject.Kind
                && row.SubjectId == ProviderScimConsumerTests.Subject.Id
                && row.GroupId == group,
            token);

    private static async Task<string[]> GroupsAsync(
        ScimGraphContext host,
        CancellationToken token
    )
    {
        var groups = await new ScimMembershipService(host)
            .DirectGroups(
                ProviderScimConsumerTests.DirectoryId,
                ProviderScimConsumerTests.Subject)
            .OrderBy(row => row.Value)
            .ToListAsync(token);

        return groups
            .Select(row => row.Value)
            .ToArray();
    }

    private static async Task<LocalResult> ChangeAsync(
        ScimGraphContext host,
        ProviderNativeCommandProbe native,
        Exception expected,
        CancellationToken token
    )
    {
        var original = new ScimMembership
        {
            DirectoryId = ProviderScimConsumerTests.DirectoryId,
            SubjectKind = ProviderScimConsumerTests.Subject.Kind,
            SubjectId = ProviderScimConsumerTests.Subject.Id,
            GroupId = "D",
        };

        host.Memberships.Add(original);
        var before = native.Capture();
        var changed = await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, token);
        var added = native
            .Capture()
            .Since(before);

        before = native.Capture();
        var unchanged = await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, token);
        var noop = native
            .Capture()
            .Since(before);

        host.Memberships.Remove(original);
        before = native.Capture();

        var failure = await Record.ExceptionAsync(() => host.SaveGraphHostChangesAsync(
            async cancellation =>
            {
                await host.SaveChangesAsync(cancellation);

                throw expected;
            },
            token));

        var removalRollback = native
            .Capture()
            .Since(before);

        // WHY: Graph rolls back stored effects; the Host explicitly discards stale tracked values.
        host.ChangeTracker.Clear();

        return new LocalResult(
            changed,
            unchanged,
            original.StorageId,
            ReferenceEquals(expected, failure),
            added,
            noop,
            removalRollback);
    }

    private static void AssertResult(
        LocalResult result
    )
    {
        Assert.Equal(1, result.Changed);
        Assert.Equal(0, result.Unchanged);
        Assert.True(result.OriginalFailurePreserved);
        Assert.True(result.AddedStorageId > 0);
        Assert.True(result.Add.Starts > 0);
        Assert.True(result.RemovalRollback.Starts > 0);

        foreach (var sample in new[] { result.Add, result.Noop, result.RemovalRollback })
        {
            if (sample.Stops is { } stops)
            {
                Assert.Equal(sample.Starts, stops);
                Assert.Equal(0L, sample.Failures);
            }
        }
    }

    private static void AssertOriginal(
        ScimMembership original,
        string group
    )
    {
        Assert.Equal(ProviderScimConsumerTests.DirectoryId, original.DirectoryId);
        Assert.Equal(ProviderScimConsumerTests.Subject.Kind, original.SubjectKind);
        Assert.Equal(ProviderScimConsumerTests.Subject.Id, original.SubjectId);
        Assert.Equal(group, original.GroupId);
    }

    private sealed record LocalResult(
        int Changed,
        int Unchanged,
        long AddedStorageId,
        bool OriginalFailurePreserved,
        ProviderNativeCommandProbe.Sample Add,
        ProviderNativeCommandProbe.Sample Noop,
        ProviderNativeCommandProbe.Sample RemovalRollback
    );
}
