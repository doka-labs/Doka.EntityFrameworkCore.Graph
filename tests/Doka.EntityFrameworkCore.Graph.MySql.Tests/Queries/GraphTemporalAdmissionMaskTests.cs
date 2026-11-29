namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Verifies the single-source native transport of independent temporal endpoint flags.</summary>
public sealed class GraphTemporalAdmissionMaskTests
{
    private static readonly int[] s_expectedInt00000 =
    [
        0,
        0,
        0,
        0,
        0,
    ];

    private static readonly int[] s_expectedInt33120 =
    [
        3,
        3,
        1,
        2,
        0,
    ];

    private readonly GraphDatabaseFixture _fixture;

    /// <summary>Initializes the service with the borrowed Host context.</summary>
    /// <param name="fixture">The isolated native database fixture shared by the selected targets.</param>
    public GraphTemporalAdmissionMaskTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Gets each selected native target with empty and duplicate-bearing admission relations.</summary>
    public static TheoryData<string, bool> Targets
    {
        get
        {
            var data = new TheoryData<string, bool>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                data.Add(targets[index].Alias, false);
                data.Add(targets[index].Alias, true);
            }

            return data;
        }
    }

    /// <summary>Gets independent unrestricted admission controls for each selected native target.</summary>
    public static TheoryData<string, bool> AliasCases => Targets;

    /// <summary>Requires the native compiler to preserve the selected provider-family admission route.</summary>
    /// <param name="mariaDb">Whether independent MariaDB predicates replace the MySQL single-source mask.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ToQueryString_NativeCompiler_PreservesTheProviderFamilyEndpointAdmissionRoute(
        bool mariaDb
    )
    {
        // Arrange
        var version = mariaDb
            ? MySqlServerVersion.MariaDb(new Version(12, 3, 3))
            : MySqlServerVersion.MySql(new Version(8, 4, 0));

        var options = new DbContextOptionsBuilder<NativeContext>()
            .UseMySql(
                "Server=localhost;Database=graph_admission_translation;User ID=unused",
                version,
                provider => provider.UseGraphs());

        using var services = NativeServiceProviderOwner.Build(options.Options);
        options.UseInternalServiceProvider(services);
        using var context = new NativeContext(options.Options);
        var query = Query(context);

        // Act
        var sql = query.ToQueryString();

        // Assert
        Assert.Equal(
            mariaDb
                ? 2
                : 1,
            Regex.Count(
                sql,
                "FROM `graph_pair_admission`",
                RegexOptions.CultureInvariant));

        Assert.Equal(
            mariaDb
                ? 0
                : 2,
            Regex.Count(
                sql,
                "MAX\\(",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));

        if (mariaDb)
        {
            Assert.Equal(
                2,
                Regex.Count(
                    sql,
                    "EXISTS\\s*\\(",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));
        }

        Assert.Equal(
            ConnectionState.Closed,
            context.Database.GetDbConnection()
                .State);
    }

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

    /// <summary>Decodes every valid combination without merging source and target admission.</summary>
    /// <param name="mask">The native two-bit scalar.</param>
    /// <param name="source">The expected source flag.</param>
    /// <param name="target">The expected target flag.</param>
    [Theory]
    [InlineData(0, false, false)]
    [InlineData(1, true, false)]
    [InlineData(2, false, true)]
    [InlineData(3, true, true)]
    public void Source_MaskDecoding_KeepsTheTwoIndependentFlags(
        int mask,
        bool source,
        bool target
    )
    {
        // Arrange: The theory supplies the native scalar and its independent expected flags.

        // Act
        var sourceAllowed = GraphEndpointAdmissionMask.Source(mask);
        var targetAllowed = GraphEndpointAdmissionMask.Target(mask);

        // Assert
        Assert.Equal(source, sourceAllowed);
        Assert.Equal(target, targetAllowed);
    }

    /// <summary>Rejects invalid native transport before exposing either endpoint flag.</summary>
    /// <param name="mask">The out-of-domain native scalar.</param>
    [Theory]
    [InlineData(-1)]
    [InlineData(4)]
    public void Source_InvalidNativeMask_IsRejectedBeforeEitherFlagIsUsed(
        int mask
    )
    {
        // Arrange: The theory supplies an out-of-domain native scalar.

        // Act
        var failure = Assert.Throws<GraphQueryException>(() => GraphEndpointAdmissionMask.Source(mask));

        // Assert
        Assert.Equal(GraphQueryFailureReason.QualificationUndetermined, failure.Reason);
    }

    /// <summary>Prevents one alias from lending ordinary admission to a different temporal source.</summary>
    /// <param name="temporal">The accepted restricted endpoint bits.</param>
    /// <param name="restrictedSource">Ordinary source admission through a restricted mapping.</param>
    /// <param name="restrictedTarget">Ordinary target admission through a restricted mapping.</param>
    /// <param name="unrestrictedSource">Ordinary source admission through an unrestricted mapping.</param>
    /// <param name="unrestrictedTarget">Ordinary target admission through an unrestricted mapping.</param>
    /// <param name="expected">The independently allowed endpoint bits.</param>
    [Theory]
    [InlineData(0, true, true, false, false, 0)]
    [InlineData(0, true, false, false, true, 2)]
    [InlineData(1, true, true, false, false, 1)]
    [InlineData(2, true, true, false, false, 2)]
    [InlineData(0, false, false, true, true, 3)]
    [InlineData(3, false, true, true, false, 3)]
    public void Evaluate_RestrictedAndUnrestrictedAliases_KeepTheirOwnOrdinaryConditions(
        int temporal,
        bool restrictedSource,
        bool restrictedTarget,
        bool unrestrictedSource,
        bool unrestrictedTarget,
        int expected
    )
    {
        // Arrange
        var combined = MySqlGraphTemporalAdmissionQuery.Combine(
            Expression.Constant(temporal),
            Expression.Constant(restrictedSource),
            Expression.Constant(restrictedTarget),
            Expression.Constant(unrestrictedSource),
            Expression.Constant(unrestrictedTarget));

        var evaluate = Expression
            .Lambda<Func<int>>(combined)
            .Compile(preferInterpretation: true);

        // Act
        var actual = evaluate();

        // Assert
        Assert.Equal(expected, actual);
    }

    /// <summary>Exercises the actual provider-family predicates without materializing admission keys.</summary>
    private static IQueryable<int> Query(
        NativeContext context
    )
    {
        var root = context
            .Set<NativeNode>()
            .FromSqlRaw("SELECT Id FROM `graph_pair_admission`")
            .AsNoTracking();

        var admitted = Expression.Parameter(typeof(NativeNode), "admitted");
        var edge = Expression.Parameter(typeof(NativeEdge), "edge");
        var key = Expression.Property(admitted, nameof(NativeNode.Id));
        var sourceMatches = Expression.Equal(key, Expression.Property(edge, nameof(NativeEdge.FromId)));
        var targetMatches = Expression.Equal(key, Expression.Property(edge, nameof(NativeEdge.ToId)));
        Expression mask;

        if (context.Database.IsMariaDb())
        {
            // WHY: Production installs PairMask only for MySQL; MariaDB retains independent native predicates.
            var sourceAllowed = MySqlGraphSourceQuery.Any(root, Expression.Lambda(sourceMatches, admitted));
            var targetAllowed = MySqlGraphSourceQuery.Any(root, Expression.Lambda(targetMatches, admitted));
            mask = Expression.Add(
                Expression.Condition(sourceAllowed, Expression.Constant(1), Expression.Constant(0)),
                Expression.Condition(targetAllowed, Expression.Constant(2), Expression.Constant(0)));
        }
        else
        {
            mask = MySqlGraphTemporalAdmissionQuery.PairMask(root, admitted, sourceMatches, targetMatches);
        }

        return context
            .Set<NativeEdge>()
            .OrderBy(row => row.FromId)
            .ThenBy(row => row.ToId)
            .Select(Expression.Lambda<Func<NativeEdge, int>>(mask, edge));
    }

    /// <summary>Shares one physical node population through restricted and unrestricted participation.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class AliasGraph : GraphAccess<long, long, long>;

    /// <summary>Supplies the independently selected ordinary admission projection.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class AliasData : INativeHostEntity
    {
        /// <summary>Records accidental Host construction during native reads.</summary>
        public AliasData()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the physical projection identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets ordinary traversal permission.</summary>
        public bool Allowed { get; set; }
    }

    /// <summary>Retains the exact same original row under both participation aliases.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class AliasNode : INativeHostEntity
    {
        /// <summary>Records accidental Host construction during native reads.</summary>
        public AliasNode()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the physical and canonical identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the restricted alias's projection reference.</summary>
        public long RestrictedDataId { get; set; }

        /// <summary>Gets or sets the unrestricted alias's projection reference.</summary>
        public long UnrestrictedDataId { get; set; }

        /// <summary>Gets or sets the restricted alias's ordinary admission data.</summary>
        public AliasData RestrictedData { get; set; } = null!;

        /// <summary>Gets or sets the unrestricted alias's ordinary admission data.</summary>
        public AliasData UnrestrictedData { get; set; } = null!;

        /// <summary>Gets or sets restricted temporal presence, deliberately false in this fixture.</summary>
        public bool Present { get; set; }

        /// <summary>Gets or sets the optional restricted lower bound.</summary>
        public DateTime? Start { get; set; }

        /// <summary>Gets or sets the optional restricted upper bound.</summary>
        public DateTime? End { get; set; }
    }

    /// <summary>Connects the two actual originals without an independent temporal edge condition.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class AliasEdge : INativeHostEntity
    {
        /// <summary>Records accidental Host construction during native reads.</summary>
        public AliasEdge()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the independent edge identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the source canonical coordinate.</summary>
        public long Source { get; set; }

        /// <summary>Gets or sets the target canonical coordinate.</summary>
        public long Target { get; set; }
    }
}
