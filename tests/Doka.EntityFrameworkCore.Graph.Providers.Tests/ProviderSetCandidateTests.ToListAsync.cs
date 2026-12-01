namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderSetCandidateTests
{
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ToListAsync_Common_ReverseExistencePreservesOriginsTargetsAndPerTargetSelfExclusion(
        string target,
        bool candidate
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(
            host,
            cancellationToken,
            ProviderSeed.Edge(11, 1, 2),
            ProviderSeed.Edge(12, 2, 4),
            ProviderSeed.Edge(13, 2, 3),
            ProviderSeed.Edge(14, 3, 2),
            ProviderSeed.Edge(15, 5, 6),
            ProviderSeed.Edge(16, 6, 6));

        await using var transaction =
            await host.Database.BeginTransactionAsync(database.Target.ReadIsolation, cancellationToken);

        var scope = Scope(host, candidate);
        var pairs = scope
            .ConnectionsFrom(node => node.Key <= 5)
            .Where(pair => pair.Target.Key == 4 || pair.Target.Key == 6);

        var multipleTargets = scope
            .ConnectionsFrom(node => node.Key <= 3)
            .Where(pair => pair.Target.Key == 2 || pair.Target.Key == 4);

        var hostQuery = scope.Host(host.Nodes.AsNoTracking());

        // Act
        var graphOutput = await scope
            .Nodes
            .WhereExists(pairs, (node, pair) => node.Key == pair.Source.Key)
            .Select(node => node.Key)
            .ToListAsync(cancellationToken);

        var hostOutput = await hostQuery
            .GraphWhereExists(
                pairs,
                (row, pair) => row.Id == pair.Source.Key && row.Id > 1)
            .Select(row => row.Id)
            .ToListAsync(cancellationToken);

        var selfUnion = await hostQuery
            .GraphWhereExists(
                multipleTargets,
                (row, pair) => row.Id == pair.Source.Key)
            .Select(row => row.Id)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(new long[] { 1, 2, 3, 5 }, graphOutput.Order());
        Assert.Equal(new long[] { 2, 3, 5 }, hostOutput.Order());
        Assert.Equal(new long[] { 1, 2, 3 }, selfUnion.Order());
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ToListAsync_ThreeTargetConvergenceReducesOnlyExistenceAnd_PreservesAllElevenRealPairs(
        string target,
        bool candidate
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(
            host,
            cancellationToken,
            ProviderSeed.Edge(11, 1, 2),
            ProviderSeed.Edge(12, 2, 3),
            ProviderSeed.Edge(13, 3, 4),
            ProviderSeed.Edge(14, 2, 5),
            ProviderSeed.Edge(15, 5, 6),
            ProviderSeed.Edge(16, 6, 2));

        await using var transaction =
            await host.Database.BeginTransactionAsync(database.Target.ReadIsolation, cancellationToken);

        var scope = Scope(host, candidate);
        var pairs = scope
            .ConnectionsFrom(_ => true)
            .Where(pair => pair.Target.Key == 2 || pair.Target.Key == 4 || pair.Target.Key == 6);

        // Act
        var origins = await scope
            .Host(host.Nodes.AsNoTracking())
            .GraphWhereExists(
                pairs,
                (row, pair) => row.Id == pair.Source.Key)
            .Select(row => row.Id)
            .ToListAsync(cancellationToken);

        var completePairs = await pairs.ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(
            new long[]
            {
                1,
                2,
                3,
                5,
                6,
            },
            origins.Order());

        Assert.Equal(11, completePairs.Count);
        Assert.DoesNotContain(completePairs, pair => pair.Source.Key == pair.Target.Key);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ToListAsync_Existence_RejectsUnprovedDirectnessSpecializationAndKeepsTraversalConditions(
        string target,
        bool candidate
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(
            host,
            cancellationToken,
            ProviderSeed.Edge(11, 1, 2),
            ProviderSeed.Edge(12, 2, 4),
            ProviderSeed.Edge(13, 3, 4));

        await using var transaction =
            await host.Database.BeginTransactionAsync(database.Target.ReadIsolation, cancellationToken);

        var scope = Scope(host, candidate)
            .WhereTraversalEdges(edge => edge.Key != 13);

        var pairs = scope
            .ConnectionsFrom(node => node.Key <= 3)
            .Where(pair => pair.Target.Key == 4);

        var hostQuery = scope.Host(host.Nodes.AsNoTracking());

        // Act
        var origins = await hostQuery
            .GraphWhereExists(pairs, (row, pair) => row.Id == pair.Source.Key)
            .Select(row => row.Id)
            .ToListAsync(cancellationToken);

        var direct = await hostQuery
            .GraphWhereExists(
                pairs,
                (row, pair) => row.Id == pair.Source.Key && pair.IsDirect)
            .Select(row => row.Id)
            .ToListAsync(cancellationToken);

        var filtered = await hostQuery
            .GraphWhereExists(
                pairs.Where(pair => pair.Source.Key == 2),
                (row, pair) => row.Id == pair.Source.Key)
            .Select(row => row.Id)
            .ToListAsync(cancellationToken);

        var observedTarget = await hostQuery
            .GraphWhereExists(
                pairs,
                (row, pair) => row.Id == pair.Target.Key)
            .Select(row => row.Id)
            .ToListAsync(cancellationToken);

        var reflexive = await hostQuery
            .GraphWhereExists(
                scope
                    .ConnectionsFrom(_ => true)
                    .IncludingSelfPairs()
                    .Where(pair => pair.Target.Key == 4),
                (row, pair) => row.Id == pair.Source.Key)
            .Select(row => row.Id)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(new long[] { 1, 2 }, origins.Order());
        Assert.Equal(2L, Assert.Single(direct));
        Assert.Equal(2L, Assert.Single(filtered));
        Assert.Equal(4L, Assert.Single(observedTarget));
        Assert.Equal(new long[] { 1, 2, 4 }, reflexive.Order());
        Assert.Empty(host.ChangeTracker.Entries());
    }
}
