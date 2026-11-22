namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Checks independent original identity against actual native multigraph storage and mutation.</summary>
public sealed class DynamicReachabilityParallelStudyTests
{
    private readonly GraphDatabaseFixture _fixture;

    public DynamicReachabilityParallelStudyTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Gets every existing selected target and all five study strategies.</summary>
    public static TheoryData<string, int> Cases => DynamicReachabilityNativeStudyTests.Cases;

    /// <summary>Deleting one actual named original retains the other parallel path.</summary>
    [Theory(Explicit = true)]
    [Trait("Lane", "Study")]
    [MemberData(nameof(Cases))]
    public async Task ReachableAsync_NativeParallelOriginalRemoval_PreservesRemainingPath(
        string target,
        int strategy
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        host.Add(new NativeGraphInstance { Id = 7 });

        for (var node = 1; node <= 4; node++)
        {
            host.Add(
                new NativeNode
                {
                    GraphId = 7,
                    Id = node,
                    Enabled = true,
                });
        }

        await host.SaveChangesAsync(cancellationToken);
        var first = new NativeEdge
        {
            GraphId = 7,
            FromId = 1,
            ToId = 2,
        };

        var second = new NativeEdge
        {
            GraphId = 7,
            FromId = 1,
            ToId = 2,
        };

        host.AddRange(
            first,
            second,
            new NativeEdge
            {
                GraphId = 7,
                FromId = 2,
                ToId = 3,
            });

        await host.SaveChangesAsync(cancellationToken);
        host.ChangeTracker.Clear();
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var study = new NativeDynamicReachabilityStudy(host, (StudyReachabilityStrategy)strategy);
        var writer = host
            .Graph<StudyMultigraph>()
            .InGraph(7L)
            .Mutations();

        // Act
        var before = await study.ReachableAsync(1, 3, cancellationToken);
        await writer
            .Edge(first.StorageId)
            .RemoveAsync(cancellationToken);

        var afterFirst = await study.ReachableAsync(1, 3, cancellationToken);
        await writer
            .Edge(second.StorageId)
            .RemoveAsync(cancellationToken);

        var afterSecond = await study.ReachableAsync(1, 3, cancellationToken);
        var remaining = await host
            .Set<NativeEdge>()
            .Where(edge => edge.GraphId == 7)
            .Select(edge => edge.StorageId)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.NotEqual(first.StorageId, second.StorageId);
        Assert.True(before);
        Assert.True(afterFirst);
        Assert.False(afterSecond);
        Assert.Single(remaining);
        Assert.DoesNotContain(first.StorageId, remaining);
        Assert.DoesNotContain(second.StorageId, remaining);
        Assert.Equal(2, study.MutationUpdates);
    }

    private static void Configure(
        ModelBuilder model
    )
    {
        NativeGraphDefinitions.ConfigureScalarHost(model);
        model.HasGraph<StudyMultigraph>(graph =>
        {
            graph
                .HasIdentity("study.native.multigraph")
                .IsDirected()
                .IsMultigraph()
                .AllowSelfEdges();

            graph.Instances<NativeGraphInstance>(source => source.HasGraphKey(row => row.Id));
            graph.Nodes<NativeNode>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.Edges<NativeEdge>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasEdgeKey(row => row.StorageId)
                .HasSource(row => row.FromId)
                .HasTarget(row => row.ToId));
        });
    }

    /// <summary>Retains the native original locator as the public independent multigraph edge identity.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class StudyMultigraph : GraphAccess<long, long, long> { }
}
