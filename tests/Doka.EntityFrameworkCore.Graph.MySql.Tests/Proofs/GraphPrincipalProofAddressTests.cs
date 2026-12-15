namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>
/// Initializes private edge proofs whose endpoint coordinates exist only on the referenced node rows, read through
/// the staged principal population.
/// </summary>
public sealed class GraphPrincipalProofAddressTests
{
    private static readonly Guid s_first = Guid.Parse("00112233-4455-6677-8899-aabbccddeeff");
    private static readonly Guid s_second = Guid.Parse("ffeeddcc-bbaa-9988-7766-554433221100");
    private readonly GraphDatabaseFixture _fixture;

    public GraphPrincipalProofAddressTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>
    /// After the private proofs are initialized, the edge version is readable and the edge can be removed; its
    /// endpoint codes are read from the referenced nodes, and afterwards the edge is absent.
    /// </summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task RemoveAsync_InitializedEdgeWithReferencedEndpoints_ReadsTheVersionAndRemovesTheEdge(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = context
            .Graph<ReferenceGraph>()
            .InGraph(7L)
            .Structural();

        await graph
            .Maintenance()
            .InitializePrivateProofsAsync(cancellationToken);

        var edge = graph
            .Mutations()
            .Edge(101L);

        // Act
        var version = await edge.ReadVersionAsync(cancellationToken);
        var removed = await edge
            .IfVersion(version)
            .RemoveAsync(cancellationToken);

        var afterRemoval = await Record.ExceptionAsync(() => edge.ReadVersionAsync(cancellationToken));
        var remainingEdges = await context
            .Set<ReferenceEdge>()
            .CountAsync(cancellationToken);

        var remainingNodes = await context
            .Set<ReferenceNode>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphRemoveOutcome.Removed, removed.Outcome);
        Assert.IsType<GraphReferenceException>(afterRemoval);
        Assert.Equal(0, remainingEdges);
        Assert.Equal(2, remainingNodes);
    }

    /// <summary>Before the private proofs are initialized, reading the edge version is rejected.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ReadVersionAsync_UninitializedPrivateProofs_IsRejected(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => context
            .Graph<ReferenceGraph>()
            .InGraph(7L)
            .Mutations()
            .Edge(101L)
            .ReadVersionAsync(cancellationToken));

        var remainingEdges = await context
            .Set<ReferenceEdge>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(
            "Initialize the complete existing private proof state before ordinary writes.",
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Message);

        Assert.Equal(1, remainingEdges);
    }

    /// <summary>
    /// A simple edge is identified by its endpoint codes, which exist only on the referenced nodes; its private proof
    /// address is read from those principals, so the version is readable and the edge can be removed.
    /// </summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task RemoveAsync_SimpleEdgeIdentifiedByReferencedEndpoints_ReadsTheVersionAndRemovesTheEdge(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken, keyed: false);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = context
            .Graph<SimpleReferenceGraph>()
            .InGraph(7L)
            .Structural();

        await graph
            .Maintenance()
            .InitializePrivateProofsAsync(cancellationToken);

        var edge = graph
            .Mutations()
            .Edge(s_first, s_second);

        // Act
        var version = await edge.ReadVersionAsync(cancellationToken);
        var removed = await edge
            .IfVersion(version)
            .RemoveAsync(cancellationToken);

        var afterRemoval = await Record.ExceptionAsync(() => edge.ReadVersionAsync(cancellationToken));
        var remainingEdges = await context
            .Set<ReferenceEdge>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphRemoveOutcome.Removed, removed.Outcome);
        Assert.IsType<GraphReferenceException>(afterRemoval);
        Assert.Equal(0, remainingEdges);
    }

    /// <summary>
    /// Validating the initialized version proofs reads every edge's endpoint codes from its referenced nodes; it
    /// reports nothing for intact proofs and one version-proof finding when the edge's proof row was deleted.
    /// </summary>
    [Theory]
    [MemberData(nameof(KeyedCases))]
    public async Task ValidateAsync_InitializedProofsWithReferencedEndpoints_ReportsOnlyMissingProofs(
        string target,
        bool keyed,
        bool deleteProof
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken, keyed);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var options = new GraphValidationOptions { Areas = GraphValidationAreas.VersionProofs };
        (GraphValidationAreas Areas, long? Total, int Listed) report;

        // Act
        if (keyed)
        {
            var maintenance = context
                .Graph<ReferenceGraph>()
                .InGraph(7L)
                .Maintenance();

            await maintenance.InitializePrivateProofsAsync(cancellationToken);
            await DeleteEdgeProofAsync(context, deleteProof, cancellationToken);
            var actual = await maintenance.ValidateAsync(options, cancellationToken);
            report = (actual.ValidatedAreas, actual.TotalFindingCount.Value, actual.Findings.Count);
        }
        else
        {
            var maintenance = context
                .Graph<SimpleReferenceGraph>()
                .InGraph(7L)
                .Maintenance();

            await maintenance.InitializePrivateProofsAsync(cancellationToken);
            await DeleteEdgeProofAsync(context, deleteProof, cancellationToken);
            var actual = await maintenance.ValidateAsync(options, cancellationToken);
            report = (actual.ValidatedAreas, actual.TotalFindingCount.Value, actual.Findings.Count);
        }

        // Assert
        var findings = deleteProof
            ? 1
            : 0;

        Assert.Equal((GraphValidationAreas.VersionProofs, (long?)findings, findings), report);
    }

    public static TheoryData<string, bool, bool> KeyedCases()
    {
        var cases = new TheoryData<string, bool, bool>();

        foreach (var target in GraphDirectReadTests.SelectedTargets)
        {
            cases.Add(target, true, false);
            cases.Add(target, true, true);
            cases.Add(target, false, false);
            cases.Add(target, false, true);
        }

        return cases;
    }

    private static async Task DeleteEdgeProofAsync(
        DbContext context,
        bool deleteProof,
        CancellationToken cancellationToken
    )
    {
        if (deleteProof)
        {
            await context.Database.ExecuteSqlRawAsync("DELETE FROM `ReferenceEdgeProofs`", cancellationToken);
        }
    }

    private async Task<NativeDatabase> CreateAsync(
        string target,
        CancellationToken cancellationToken,
        bool keyed = true
    )
    {
        var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, keyed),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.ExecuteSqlRawAsync("INSERT INTO `ReferenceGraphs` VALUES (7)", cancellationToken);
        await context.Database.ExecuteSqlRawAsync(
            "INSERT INTO `ReferenceNodes` (`GraphId`,`StorageId`,`Code`) VALUES (7,1,{0}),(7,2,{1})",
            [s_first.ToByteArray(true), s_second.ToByteArray(true)],
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            "INSERT INTO `ReferenceEdges` (`GraphId`,`Id`,`FromStorageId`,`ToStorageId`) VALUES (7,101,1,2)",
            cancellationToken);

        return database;
    }

    private static void Configure(
        ModelBuilder model,
        bool keyed
    )
    {
        model
            .Entity<ReferenceInstance>()
            .ToTable("ReferenceGraphs")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<ReferenceInstance>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        var node = model
            .Entity<ReferenceNode>()
            .ToTable("ReferenceNodes")
            .UseStorageEngine("InnoDB");

        node.HasKey(row => new
        {
            row.GraphId,
            row.StorageId,
        });

        node
            .Property(row => row.Code)
            .HasColumnType("binary(16)");

        node.HasAlternateKey(row => new
        {
            row.GraphId,
            row.Code,
        });

        var edge = model
            .Entity<ReferenceEdge>()
            .ToTable("ReferenceEdges")
            .UseStorageEngine("InnoDB");

        edge.HasKey(row => new
        {
            row.GraphId,
            row.Id,
        });

        edge
            .HasOne(row => row.From)
            .WithMany()
            .HasForeignKey(row => new
            {
                row.GraphId,
                row.FromStorageId,
            })
            .OnDelete(DeleteBehavior.Restrict);

        edge
            .HasOne(row => row.To)
            .WithMany()
            .HasForeignKey(row => new
            {
                row.GraphId,
                row.ToStorageId,
            })
            .OnDelete(DeleteBehavior.Restrict);

        if (keyed)
        {
            model.HasGraph<ReferenceGraph>(graph =>
            {
                Declare(graph, "proof.principal-address", true);
                graph.Edges<ReferenceEdge>(source => source
                    .HasGraphKey(row => row.GraphId)
                    .HasEdgeKey(row => row.Id)
                    .HasSourceReference<ReferenceNode>(row => row.From!)
                    .HasTargetReference<ReferenceNode>(row => row.To!)
                    .PrivateProofs(proofs => proofs
                        .Version()
                        .Incarnation()
                        .ToTable("ReferenceEdgeProofs")));
            });
        }
        else
        {
            model.HasGraph<SimpleReferenceGraph>(graph =>
            {
                Declare(graph, "proof.principal-endpoints", false);
                graph.Edges<ReferenceEdge>(source => source
                    .HasGraphKey(row => row.GraphId)
                    .HasSourceReference<ReferenceNode>(row => row.From!)
                    .HasTargetReference<ReferenceNode>(row => row.To!)
                    .PrivateProofs(proofs => proofs
                        .Version()
                        .Incarnation()
                        .ToTable("ReferenceEdgeProofs")));
            });
        }
    }

    private static void Declare<TGraph>(
        GraphModelBuilder<TGraph> graph,
        string identity,
        bool multigraph
    )
        where TGraph : GraphAccess
    {
        graph
            .HasIdentity(identity)
            .IsDirected()
            .PrivateInstanceProofs(proofs => proofs
                .Version()
                .Incarnation()
                .ToTable("ReferenceInstanceProofs"));

        if (multigraph)
        {
            graph.IsMultigraph();
        }

        graph.Instances<ReferenceInstance>(source => source.HasGraphKey(row => row.Id));
        graph.Nodes<ReferenceNode>(source => source
            .HasGraphKey(row => row.GraphId)
            .HasNodeKey(row => row.Code));
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ReferenceGraph : GraphAccess<long, Guid, long>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SimpleReferenceGraph : GraphAccess<long, Guid>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ReferenceInstance
    {
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ReferenceNode
    {
        public long GraphId { get; set; }
        public long StorageId { get; set; }
        public Guid Code { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ReferenceEdge
    {
        public long GraphId { get; set; }
        public long Id { get; set; }
        public long FromStorageId { get; set; }
        public long ToStorageId { get; set; }
        public ReferenceNode? From { get; set; }
        public ReferenceNode? To { get; set; }
    }
}
