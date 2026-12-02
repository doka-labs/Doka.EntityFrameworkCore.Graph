namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Requires one flat physical table behind every source that a current native write reads.</summary>
public sealed class GraphPhysicalReadBasisTests
{
    private readonly GraphDatabaseFixture _fixture;

    public GraphPhysicalReadBasisTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    public static TheoryData<string, string> Layouts()
    {
        var cases = new TheoryData<string, string>();

        foreach (var target in GraphDirectReadTests.SelectedTargets)
        {
            foreach (var layout in new[] { "flat", "derived", "tpt", "split" })
            {
                cases.Add(target, layout);
            }
        }

        return cases;
    }

    /// <summary>
    /// A flat edge table qualifies for a native write; a derived TPH type, a TPT hierarchy or a split entity does not,
    /// and the write is rejected before it touches the database.
    /// </summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task RemoveAsync_EdgeTableLayout_QualifiesOnlyOneFlatTable(
        string target,
        string layout
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, layout),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.ExecuteSqlRawAsync("INSERT INTO `BasisNodes` (`Id`) VALUES (1),(2)", cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var edge = context
            .Graph<BasisGraph>()
            .InGraph(7L)
            .Structural()
            .Mutations()
            .Edge(101L);

        // Act
        var support = edge.InspectSupport(GraphEdgeMutationOperation.Remove);
        var failure = await Record.ExceptionAsync(() => edge.RemoveAsync(cancellationToken));

        // Assert
        if (layout is "flat")
        {
            Assert.NotEqual(GraphSupportStatus.Unsupported, support.Status);
            Assert.Null(failure);
        }
        else
        {
            Assert.Equal(GraphSupportStatus.Unsupported, support.Status);
            Assert.Equal(
                GraphQueryFailureReason.UnsupportedCombination,
                Assert.IsType<GraphQueryException>(failure)
                    .Reason);
        }
    }

    private static void Configure(
        ModelBuilder model,
        string layout
    )
    {
        model
            .Entity<BasisNode>()
            .ToTable("BasisNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<BasisNode>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        var edge = model
            .Entity<BasisEdge>()
            .ToTable("BasisEdges")
            .UseStorageEngine("InnoDB");

        edge.HasKey(row => row.Id);
        edge
            .Property(row => row.Id)
            .ValueGeneratedNever();

        switch (layout)
        {
            case "derived":
                model.Entity<BasisSpecialEdge>();
                break;
            case "tpt":
                model
                    .Entity<BasisSpecialEdge>()
                    .ToTable("BasisSpecialEdges")
                    .UseStorageEngine("InnoDB");

                edge.UseTptMappingStrategy();
                break;
            case "split":
                edge.SplitToTable("BasisEdgeNotes", table => table.Property(row => row.Note));
                break;
            default:
                model.Ignore<BasisSpecialEdge>();
                break;
        }

        model.HasGraph<BasisGraph>(graph =>
        {
            graph
                .HasIdentity("physical.read.basis")
                .IsDirected()
                .IsMultigraph()
                .FixedInstance(7L);

            graph.Nodes<BasisNode>(source => source.HasNodeKey(row => row.Id));
            graph.Edges<BasisEdge>(source => source
                .HasEdgeKey(row => row.Id)
                .HasSource(row => row.Source)
                .HasTarget(row => row.Target));
        });
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class BasisGraph : GraphAccess<long, long, long>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class BasisNode
    {
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public class BasisEdge
    {
        public long Id { get; set; }
        public long Source { get; set; }
        public long Target { get; set; }
        public string? Note { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class BasisSpecialEdge : BasisEdge
    {
        public string? Special { get; set; }
    }
}
