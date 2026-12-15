namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphTemporalAdmissionMaskTests
{
    /// <summary>Preserves empty, duplicate and self-edge semantics through actual native SQL execution.</summary>
    /// <param name="target">The pinned native target alias.</param>
    /// <param name="empty">Whether no canonical node is temporally admitted.</param>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task ToListAsync_EmptyDuplicatesAndSelfEdges_PreserveIndependentNativeFlags(
        string target,
        bool empty
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using (var seed = database.CreateContext())
        {
            seed.Add(new NativeGraphInstance { Id = 7 });

            for (long id = 1; id <= 3; id++)
            {
                seed.Add(
                    new NativeNode
                    {
                        GraphId = 7,
                        Id = id,
                        Enabled = true,
                    });
            }

            foreach (var edge in new[]
                {
                    (1L, 1L),
                    (1L, 2L),
                    (2L, 3L),
                    (3L, 1L),
                    (3L, 3L),
                })
            {
                seed.Add(
                    new NativeEdge
                    {
                        GraphId = 7,
                        FromId = edge.Item1,
                        ToId = edge.Item2,
                        Enabled = true,
                    });
            }

            await seed.SaveChangesAsync(cancellationToken);
        }

        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            "CREATE TEMPORARY TABLE `graph_pair_admission` (`Id` bigint NOT NULL) ENGINE=InnoDB",
            cancellationToken);

        if (!empty)
        {
            await context.Database.ExecuteSqlRawAsync(
                "INSERT INTO `graph_pair_admission` VALUES (1),(1),(2)",
                cancellationToken);
        }

        using var observation = database.Probe.Observe();

        // Act
        var masks = await Query(context)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(
            empty
                ? s_expectedInt00000
                : s_expectedInt33120,
            masks);

        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Requires each participation alias to satisfy its own temporal and ordinary conditions.</summary>
    /// <param name="target">The selected native database target.</param>
    /// <param name="unrestrictedAllowed">Whether the target's unrestricted Host projection permits traversal.</param>
    [Theory]
    [MemberData(nameof(AliasCases))]
    public async Task ToListAsync_RestrictedAlias_CannotLendOrdinaryAdmissionToAnUnrestrictedAlias(
        string target,
        bool unrestrictedAllowed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model =>
            {
                var data = model
                    .Entity<AliasData>()
                    .ToTable("TemporalAliasData")
                    .UseStorageEngine("InnoDB");

                data.HasKey(row => row.Id);
                data
                    .Property(row => row.Id)
                    .ValueGeneratedNever();

                var nodes = model
                    .Entity<AliasNode>()
                    .ToTable("TemporalAliasNodes")
                    .UseStorageEngine("InnoDB");

                nodes.HasKey(row => row.Id);
                nodes
                    .Property(row => row.Id)
                    .ValueGeneratedNever();

                nodes
                    .HasOne(row => row.RestrictedData)
                    .WithMany()
                    .HasForeignKey(row => row.RestrictedDataId)
                    .OnDelete(DeleteBehavior.Restrict);

                nodes
                    .HasOne(row => row.UnrestrictedData)
                    .WithMany()
                    .HasForeignKey(row => row.UnrestrictedDataId)
                    .OnDelete(DeleteBehavior.Restrict);

                var edges = model
                    .Entity<AliasEdge>()
                    .ToTable("TemporalAliasEdges")
                    .UseStorageEngine("InnoDB");

                edges.HasKey(row => row.Id);
                edges
                    .Property(row => row.Id)
                    .ValueGeneratedNever();

                model.HasGraph<AliasGraph>(graph =>
                {
                    graph
                        .HasIdentity("native.temporal-alias-admission")
                        .FixedInstance(7L)
                        .IsDirected()
                        .IsMultigraph();

                    graph.Nodes<AliasNode>(node => node
                        .HasNodeKey(row => row.Id)
                        .HasEntity(row => row.RestrictedData)
                        .Validity(validity => validity
                            .SingleInterval(row => row.Start, row => row.End)
                            .HasPresence(row => row.Present)));

                    graph.HostNodes<AliasNode>(node => node
                        .HasNodeKey(row => row.Id)
                        .HasEntity(row => row.UnrestrictedData));

                    graph.Edges<AliasEdge>(edge => edge
                        .HasEdgeKey(row => row.Id)
                        .HasSource(row => row.Source)
                        .HasTarget(row => row.Target));
                });
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using (var seed = database.CreateContext())
        {
            seed.AddRange(
                new AliasData
                {
                    Id = 1,
                    Allowed = true,
                },
                new AliasData
                {
                    Id = 2,
                    Allowed = unrestrictedAllowed,
                });

            await seed.SaveChangesAsync(cancellationToken);
            seed.AddRange(
                new AliasNode
                {
                    Id = 1,
                    RestrictedDataId = 1,
                    UnrestrictedDataId = 1,
                },
                new AliasNode
                {
                    Id = 2,
                    RestrictedDataId = 1,
                    UnrestrictedDataId = 2,
                });

            seed.Add(
                new AliasEdge
                {
                    Id = 101,
                    Source = 1,
                    Target = 2,
                });

            await seed.SaveChangesAsync(cancellationToken);
        }

        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = context
            .Graph<AliasGraph>()
            .InGraph(7)
            .AsOf(
                new DateTime(
                    2026,
                    11,
                    2,
                    0,
                    0,
                    0,
                    DateTimeKind.Utc))
            .WhereTraversalNodeData<AliasData>(row => row.Allowed);

        using var observation = database.Probe.Observe();

        // Act
        var reached = await graph
            .ReachableFrom(1)
            .Select(node => node.Key)
            .ToListAsync(cancellationToken);

        var pair = await graph.CanReachAsync(1, 2, cancellationToken);

        // Assert
        Assert.Equal(
            unrestrictedAllowed
                ? new long[] { 2 }
                : [],
            reached);

        Assert.Equal(unrestrictedAllowed, pair);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }
}
