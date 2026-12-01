namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderIdentityContractTests
{
    /// <summary>Reads composed enum/Guid identities and writes endpoint FKs through native principal joins.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task AddNamedEdgeAsync_CompositeConvertedKeys_PreservePrincipalJoinReadsAndWrites(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host =
            database.CreateContext<JoinedIdentityContext>(options => new JoinedIdentityContext(options));

        await host.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var first = new JoinedIdentityKey(
            JoinedIdentityKind.User,
            new JoinedIdentityId(Guid.Parse("018dbeef-1234-4567-8901-000000000001")));

        var second = new JoinedIdentityKey(
            JoinedIdentityKind.Group,
            new JoinedIdentityId(Guid.Parse("018dbeef-1234-4567-8901-000000000002")));

        var third = new JoinedIdentityKey(
            JoinedIdentityKind.Group,
            new JoinedIdentityId(Guid.Parse("018dbeef-1234-4567-8901-000000000003")));

        host.AddRange(
            JoinedIdentityNode.Create(11, first),
            JoinedIdentityNode.Create(22, second),
            JoinedIdentityNode.Create(33, third));

        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        host.ChangeTracker.Clear();
        var graph = host
            .Graph<JoinedIdentityGraph>()
            .InGraph(1L);

        // Act
        var added = await graph
            .Mutations()
            .AddNamedEdgeAsync(41L, new EdgeInput<JoinedIdentityKey>(first, second), cancellationToken);

        var tail = await graph
            .Mutations()
            .AddNamedEdgeAsync(42L, new EdgeInput<JoinedIdentityKey>(second, third), cancellationToken);

        var reached = await graph
            .ReachableFrom(first)
            .ToListAsync(cancellationToken);

        var persisted = await host
            .Set<JoinedIdentityEdge>()
            .AsNoTracking()
            .OrderBy(row => row.Id)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphAddOutcome.Added, added.Outcome);
        Assert.Equal(GraphAddOutcome.Added, tail.Outcome);
        Assert.Equal(
            new[] { second, third },
            reached
                .Select(node => node.Key)
                .OrderBy(key => key.Id.Value));

        Assert.Equal(new long[] { 11, 22 }, persisted.Select(row => row.FromStorageId));
        Assert.Equal(new long[] { 22, 33 }, persisted.Select(row => row.ToStorageId));
        Assert.Empty(host.ChangeTracker.Entries());
    }

    /// <summary>Uses explicit shadow and private field mappings without reading CLR entity getters.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task AddNamedEdgeAsync_ShadowAndFieldKeys_RemainWritableAndQueryableNativeIdentities(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host =
            database.CreateContext<FieldIdentityContext>(options => new FieldIdentityContext(options));

        await host.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var shadow = new ShadowIdentityNode { StorageId = 11 };
        host.Add(shadow);
        host
            .Entry(shadow)
            .Property<long>("Canonical")
            .CurrentValue = 101;

        host.AddRange(new FieldIdentityNode(22, 202), new FieldIdentityNode(33, 303));
        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        host.ChangeTracker.Clear();
        var graph = host
            .Graph<FieldIdentityGraph>()
            .InGraph(1L);

        // Act
        var first = await graph
            .Mutations()
            .AddNamedEdgeAsync(1L, new EdgeInput<long>(101, 202), cancellationToken);

        var second = await graph
            .Mutations()
            .AddNamedEdgeAsync(2L, new EdgeInput<long>(202, 303), cancellationToken);

        var reached = await graph
            .ReachableFrom(101)
            .ToListAsync(cancellationToken);

        var path = await graph
            .PathsBetween(101, 303)
            .ShortestAsync(cancellationToken);

        var fields = await host
            .Set<FieldIdentityNode>()
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphAddOutcome.Added, first.Outcome);
        Assert.Equal(GraphAddOutcome.Added, second.Outcome);
        Assert.Equal(
            new long[] { 202, 303 },
            reached
                .Select(node => node.Key)
                .Order());

        Assert.Equal(new long[] { 1, 2 }, path.Path!.Select(step => step.Edge.Key));
        Assert.Equal(
            new long[] { 202, 303 },
            fields
                .Select(node => node.ReadIdentity())
                .Order());

        Assert.Empty(host.ChangeTracker.Entries());
    }
}
