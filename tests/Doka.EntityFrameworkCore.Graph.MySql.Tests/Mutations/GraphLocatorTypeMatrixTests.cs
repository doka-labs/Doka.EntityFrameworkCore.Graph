namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Runs proofs, reads and removal over Host tables whose physical primary key has another native type.</summary>
public sealed class GraphLocatorTypeMatrixTests
{
    private readonly GraphDatabaseFixture _fixture;

    public GraphLocatorTypeMatrixTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    public static TheoryData<string, string> LocatorTypes()
    {
        var cases = new TheoryData<string, string>();

        foreach (var target in GraphDirectReadTests.SelectedTargets)
        {
            foreach (var type in new[]
                {
                    "datetime",
                    "date",
                    "time",
                    "float",
                    "double",
                    "bit",
                    "year",
                })
            {
                cases.Add(target, type);
            }
        }

        return cases;
    }

    /// <summary>
    /// A Host table whose physical primary key is a temporal, approximate, BIT or YEAR column is not physically
    /// seekable: structural reads over it still answer correctly, while a native edge removal is rejected before it
    /// changes anything.
    /// </summary>
    [Theory]
    [MemberData(nameof(LocatorTypes))]
    public Task RemoveAsync_NonSeekableLocator_ReadsButRejectsNativeWrites(
        string target,
        string type
    ) => type switch
    {
        "datetime" => RunAsync(
            target,
            new DateTime(
                2026,
                1,
                1,
                10,
                0,
                0,
                1,
                DateTimeKind.Unspecified),
            new DateTime(
                2026,
                1,
                1,
                10,
                0,
                0,
                2,
                DateTimeKind.Unspecified),
            new DateTime(
                2026,
                1,
                1,
                10,
                0,
                0,
                3,
                DateTimeKind.Unspecified),
            "datetime(6)"),
        "date" => RunAsync(
            target,
            new DateOnly(2026, 1, 1),
            new DateOnly(2026, 1, 2),
            new DateOnly(2026, 1, 3),
            "date"),
        "time" => RunAsync(target, new TimeOnly(10, 0, 1), new TimeOnly(10, 0, 2), new TimeOnly(10, 0, 3), "time(6)"),
        "float" => RunAsync(target, 1.5f, 2.5f, 3.5f, "float"),
        "double" => RunAsync(target, 1.5d, 2.5d, 3.5d, "double"),
        "bit" => RunAsync(target, 1UL, 2UL, 3UL, "bit(8)"),
        _ => RunAsync<short>(target, 2001, 2002, 2003, "year"),
    };

    private async Task RunAsync<TLocator>(
        string target,
        TLocator first,
        TLocator second,
        TLocator edge,
        string columnType
    )
        where TLocator : notnull
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure<TLocator>(model, columnType),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        context.Add(
            new LocatorNode<TLocator>
            {
                Locator = first,
                Code = 1,
            });

        context.Add(
            new LocatorNode<TLocator>
            {
                Locator = second,
                Code = 2,
            });

        context.Add(
            new LocatorEdge<TLocator>
            {
                Locator = edge,
                Id = 101,
                From = 1,
                To = 2,
            });

        await context.SaveChangesAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = context
            .Graph<LocatorGraph>()
            .InGraph(7L)
            .Structural();

        // Act
        var forward = await graph.CanReachAsync(1L, 2L, cancellationToken);
        var backward = await graph.CanReachAsync(2L, 1L, cancellationToken);
        var failure = await Record.ExceptionAsync(() => graph
            .Mutations()
            .Edge(101L)
            .RemoveAsync(cancellationToken));

        // Assert
        Assert.True(forward);
        Assert.False(backward);
        Assert.Equal(
            GraphQueryFailureReason.UnsupportedCombination,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.Equal(
            1,
            await context
                .Set<LocatorEdge<TLocator>>()
                .CountAsync(cancellationToken));

        Assert.True(await graph.CanReachAsync(1L, 2L, cancellationToken));
    }

    private static void Configure<TLocator>(
        ModelBuilder model,
        string columnType
    )
        where TLocator : notnull
    {
        var node = model
            .Entity<LocatorNode<TLocator>>()
            .ToTable("LocatorNodes")
            .UseStorageEngine("InnoDB");

        node.HasKey(row => row.Locator);
        node
            .Property(row => row.Locator)
            .HasColumnType(columnType)
            .ValueGeneratedNever();

        var edge = model
            .Entity<LocatorEdge<TLocator>>()
            .ToTable("LocatorEdges")
            .UseStorageEngine("InnoDB");

        edge.HasKey(row => row.Locator);
        edge
            .Property(row => row.Locator)
            .HasColumnType(columnType)
            .ValueGeneratedNever();

        model.HasGraph<LocatorGraph>(graph =>
        {
            graph
                .HasIdentity("locator.type.matrix")
                .IsDirected()
                .IsMultigraph()
                .FixedInstance(7L);

            graph.Nodes<LocatorNode<TLocator>>(source => source.HasNodeKey(row => row.Code));
            graph.Edges<LocatorEdge<TLocator>>(source => source
                .HasEdgeKey(row => row.Id)
                .HasSource(row => row.From)
                .HasTarget(row => row.To));
        });
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class LocatorGraph : GraphAccess<long, long, long>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class LocatorNode<TLocator>
        where TLocator : notnull
    {
        public TLocator Locator { get; set; } = default!;
        public long Code { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class LocatorEdge<TLocator>
        where TLocator : notnull
    {
        public TLocator Locator { get; set; } = default!;
        public long Id { get; set; }
        public long From { get; set; }
        public long To { get; set; }
    }
}
