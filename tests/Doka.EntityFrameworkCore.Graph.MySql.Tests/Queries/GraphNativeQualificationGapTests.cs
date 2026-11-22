namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Exercises native principal, projected-host and pooled-filter qualification boundaries.</summary>
public sealed class GraphNativeQualificationGapTests
{
    /// <summary>Identifies three distinct failures of an actual physical principal relationship.</summary>
    public enum PrincipalFailure
    {
        /// <summary>The physical principal does not exist.</summary>
        Missing,

        /// <summary>The physical principal belongs to another graph scope.</summary>
        WrongScope,

        /// <summary>The physical principal is excluded by this graph's source predicate.</summary>
        NonParticipating,
    }

    private static readonly bool[] s_expectedBoolFalseTrueTrue = [false, true, true];

    private static readonly Guid s_start = new("11111111-1111-1111-1111-111111111111");
    private static readonly Guid s_goal = new("22222222-2222-2222-2222-222222222222");
    private static readonly Guid s_excluded = new("99999999-9999-9999-9999-999999999999");
    private readonly GraphDatabaseFixture _fixture;

    /// <summary>Uses isolated databases from the native assembly fixture.</summary>
    public GraphNativeQualificationGapTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Gets each principal failure on every selected native target.</summary>
    public static TheoryData<string, PrincipalFailure> PrincipalCases
    {
        get
        {
            var cases = new TheoryData<string, PrincipalFailure>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, PrincipalFailure.Missing);
                cases.Add(target.Alias, PrincipalFailure.WrongScope);
                cases.Add(target.Alias, PrincipalFailure.NonParticipating);
            }

            return cases;
        }
    }

    /// <summary>Gets permitted, EF-hidden, data-denied and differently scoped projected middle nodes.</summary>
    public static TheoryData<string, long, bool> ProjectionCases
    {
        get
        {
            var cases = new TheoryData<string, long, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, 2, true);
                cases.Add(target.Alias, 3, false);
                cases.Add(target.Alias, 4, false);
                cases.Add(target.Alias, 5, false);
                cases.Add(target.Alias, 6, false);
            }

            return cases;
        }
    }

    [Theory]
    [MemberData(nameof(PrincipalCases))]
    public async Task ShortestAsync_PhysicalLongPrincipalFailures_AreClassifiedBeforeAGuidPathOrAnswerEscapes(
        string target,
        PrincipalFailure failure
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            static _ => { },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = CreateContext(database);
        var physical = await SeedJoinedAsync(context, failure, cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = context
            .Graph<JoinedGraph>()
            .InGraph(7)
            .Structural();

        var descriptor = GraphModelMapping.Get(context.Model, typeof(JoinedGraph));
        var edge = descriptor.Sources.Single(source => source.Kind is GraphSourceKind.Edge);
        using var observation = database.Probe.Observe();

        // Act
        var pathError = await Record.ExceptionAsync(async () =>
            await graph
                .PathsBetween(s_start, s_goal)
                .ShortestAsync(cancellationToken));

        var answerError = await Record.ExceptionAsync(async () =>
            await graph.CanReachAsync(s_start, s_goal, cancellationToken));

        // Assert
        Assert.Equal(GraphEndpointBindingKind.PrincipalJoin, edge.SourceKey!.BindingKind);
        Assert.Equal(GraphEndpointBindingKind.PrincipalJoin, edge.TargetKey!.BindingKind);
        Assert.Equal(typeof(Guid), edge.TargetKey.CanonicalType);
        Assert.All(edge.TargetKey.DependentForeignKey, component => Assert.Equal(typeof(long), component.ClrType));
        Assert.True(physical.NativeForeignKeys >= 2);
        Assert.Equal(failure is not PrincipalFailure.Missing, physical.Exists);
        Assert.Equal(
            failure switch
            {
                PrincipalFailure.Missing => null,
                PrincipalFailure.WrongScope => 8,
                _ => 7,
            },
            physical.GraphId);

        Assert.Equal(
            failure switch
            {
                PrincipalFailure.Missing => null,
                PrincipalFailure.NonParticipating => false,
                _ => true,
            },
            physical.Participates);

        Assert.Equal(
            GraphQueryFailureReason.EndpointIntegrityViolation,
            Assert.IsType<GraphQueryException>(pathError)
                .Reason);

        Assert.Equal(
            GraphQueryFailureReason.EndpointIntegrityViolation,
            Assert.IsType<GraphQueryException>(answerError)
                .Reason);

        Assert.Contains(
            database.Probe.Commands,
            command => command.Sql.Contains(
                    "`PublicId`",
                    StringComparison.Ordinal)
                && command.Sql.Contains("`ToStorageId`", StringComparison.Ordinal));

        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    [Theory]
    [MemberData(nameof(ProjectionCases))]
    public async Task ContainsNodeAsync_HasEntity_UsesItsOwnEfFilterAndScopeWithoutAnotherGraphsParticipationPredicate(
        string target,
        long middle,
        bool expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            static _ => { },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = CreateContext(database);
        context.TenantId = 42;
        await SeedProjectionAsync(context, cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = context
            .Graph<ParticipationGraph>()
            .InGraph(7)
            .Structural()
            .WhereTraversalNodes(node => node.Key == 1 || node.Key == middle || node.Key == 7)
            .WhereTraversalNodeData<ProjectedHost>(host => host.Allowed && host.HostScope == 99);

        using var observation = database.Probe.Observe();

        // Act
        var populationExists = await graph.ContainsNodeAsync(middle, cancellationToken);
        var anotherGraphMember = await context
            .Graph<ProjectedHostGraph>()
            .InGraph(99)
            .Structural()
            .ContainsNodeAsync(900 + middle, cancellationToken);

        var readableHost = await context
            .Set<ProjectedHost>()
            .AnyAsync(host => host.StorageId == 100 + middle, cancellationToken);

        var route = await graph
            .PathsBetween(1, 7)
            .ShortestAsync(cancellationToken);

        // Assert
        Assert.True(populationExists);
        Assert.False(anotherGraphMember);
        Assert.Equal(middle is not (3 or 4), readableHost);
        Assert.Equal(
            expected
                ? GraphPathOutcome.Found
                : GraphPathOutcome.NoRoute,
            route.Outcome);

        if (expected)
        {
            var path = Assert.IsType<GraphPath<long, long, SimpleEdgeKey<long>>>(route.Path);
            Assert.Equal(new long[] { 1, 2 }, path.Select(step => step.From.Key));
            Assert.Equal(new long[] { 2, 7 }, path.Select(step => step.To.Key));
        }
        else
        {
            Assert.Null(route.Path);
        }

        Assert.Contains(
            database.Probe.Commands,
            command => command.Sql.Contains(
                    "`GapProjectedHosts`",
                    StringComparison.Ordinal)
                && command.Sql.Contains("`HostScope`", StringComparison.Ordinal));

        Assert.Contains(
            database.Probe.Commands,
            command => command.Parameters.Any(parameter =>
                parameter.Name.Contains("TenantId", StringComparison.Ordinal) && Equals(parameter.Value, 42L)));

        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CreateAsyncScope_PooledFilteredRentals_ReuseTheModelAndQueryShapeWithCurrentTenantAndFlagValues(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            static _ => { },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using (var setup = CreateContext(database))
        {
            await SeedTenantsAsync(setup, cancellationToken);
        }

        var services = new ServiceCollection();

        // WHY: The local provider and all pooled rentals are disposed before the enclosing database.
        // ReSharper disable once AccessToDisposedClosure
        services.AddDbContextPool<QualificationContext>(options => database.ConfigureOptions(options, false, true), 1);
        await using var provider = services.BuildServiceProvider();
        var tenants = new long[] { 1, 2, 1 };
        var flags = new[] { false, false, true };
        var rentals = new List<RentalObservation>();

        // Act
        for (var index = 0; index < tenants.Length; index++)
        {
            await using var lease = provider.CreateAsyncScope();
            var context = lease.ServiceProvider.GetRequiredService<QualificationContext>();
            context.TenantId = tenants[index];
            context.IncludeDisabled = flags[index];
            await using var transaction = await context.Database.BeginTransactionAsync(
                IsolationLevel.RepeatableRead,
                cancellationToken);

            var graph = context
                .Graph<TenantGraph>()
                .InGraph(7)
                .Structural();

            var start = tenants[index] == 1
                ? 1L
                : 3L;

            var other = tenants[index] == 1
                ? 3L
                : 1L;

            using var observation = database.Probe.Observe();
            var visible = await graph.ContainsNodeAsync(start, cancellationToken);
            var existenceSql = database.Probe.Commands.Last(command => command.Sql.Contains(
                    "`GapTenantNodes`",
                    StringComparison.Ordinal))
                .Sql;

            var answer = await graph.CanReachAsync(start, start + 1, cancellationToken);
            var hidden = await graph.ContainsNodeAsync(other, cancellationToken);
            rentals.Add(
                new RentalObservation(
                    context,
                    context.ContextId,
                    context.Model,
                    visible,
                    hidden,
                    answer,
                    existenceSql,
                    // WHY: Keep this eager materialization explicit instead of using a spread.
                    // ReSharper disable once UseCollectionExpression
                    database.Probe.Commands.ToArray(),
                    database.Probe.OpenReaders,
                    ReferenceEquals(transaction, context.Database.CurrentTransaction)));
        }

        // Assert
        Assert.Equal(s_expectedBoolFalseTrueTrue, rentals.Select(rental => rental.Answer));
        Assert.Same(rentals[0].Context, rentals[1].Context);
        Assert.Same(rentals[1].Context, rentals[2].Context);
        Assert.Same(rentals[0].Model, rentals[1].Model);
        Assert.Same(rentals[1].Model, rentals[2].Model);
        Assert.NotEqual(rentals[0].Rental, rentals[1].Rental);
        Assert.NotEqual(rentals[1].Rental, rentals[2].Rental);
        Assert.Equal(rentals[0].ExistenceSql, rentals[1].ExistenceSql);
        Assert.Equal(rentals[1].ExistenceSql, rentals[2].ExistenceSql);

        for (var index = 0; index < rentals.Count; index++)
        {
            var rental = rentals[index];
            Assert.True(rental.Visible);
            Assert.False(rental.Hidden);
            Assert.True(rental.SameTransaction);
            Assert.Equal(0, rental.OpenReaders);
            Assert.Contains(
                rental.Commands,
                command => command.Parameters.Any(parameter =>
                    parameter.Name.Contains("TenantId", StringComparison.Ordinal)
                    && Equals(parameter.Value, tenants[index])));

            Assert.Contains(
                rental.Commands,
                command => command.Parameters.Any(parameter =>
                    parameter.Name.Contains("IncludeDisabled", StringComparison.Ordinal)
                    && Equals(parameter.Value, flags[index])));
        }
    }

    private static QualificationContext CreateContext(
        NativeDatabase database
    )
    {
        var builder = new DbContextOptionsBuilder<QualificationContext>();
        database.ConfigureOptions(builder, pooling: false, reset: true);

        return new QualificationContext(builder.Options);
    }

    private static async Task<PrincipalFacts> SeedJoinedAsync(
        QualificationContext context,
        PrincipalFailure failure,
        CancellationToken cancellationToken
    )
    {
        await context.Database.EnsureCreatedAsync(cancellationToken);
        context.AddRange(new GapInstance { Id = 7 }, new GapInstance { Id = 8 });
        context.AddRange(
            new JoinedPrincipal
            {
                StorageId = 101,
                GraphId = 7,
                PublicId = s_start,
                Participates = true,
            },
            new JoinedPrincipal
            {
                StorageId = 202,
                GraphId = 7,
                PublicId = s_goal,
                Participates = true,
            });

        if (failure is not PrincipalFailure.Missing)
        {
            context.Add(
                new JoinedPrincipal
                {
                    StorageId = 909,
                    GraphId = failure is PrincipalFailure.WrongScope
                        ? 8
                        : 7,
                    PublicId = s_excluded,
                    Participates = failure is not PrincipalFailure.NonParticipating,
                });
        }

        await context.SaveChangesAsync(cancellationToken);
        await context.Database.OpenConnectionAsync(cancellationToken);

        // WHY: Preserve actual EF/scoped native FKs while deliberately creating old corrupt host data.
        // Checks are restored before every Graph read, on this independently owned fixture connection.
        await context.Database.ExecuteSqlRawAsync("SET SESSION foreign_key_checks = 0", cancellationToken);

        try
        {
            await using var insert = context
                .Database
                .GetDbConnection()
                .CreateCommand();

            insert.CommandText = """
            INSERT INTO `GapJoinedEdges` (`StorageId`,`GraphId`,`FromStorageId`,`ToStorageId`)
            VALUES (@id,@graph,@source,@target)
            """;

            AddLongParameter(insert, "id", 1);
            AddLongParameter(insert, "graph", 7);
            AddLongParameter(insert, "source", 101);
            AddLongParameter(insert, "target", 909);
            await insert.ExecuteNonQueryAsync(cancellationToken);
        }
        finally
        {
            await context.Database.ExecuteSqlRawAsync("SET SESSION foreign_key_checks = 1", CancellationToken.None);
        }

        context.ChangeTracker.Clear();
        var physical = await context
            .Set<JoinedPrincipal>()
            .Where(row => row.StorageId == 909)
            .Select(row => new
            {
                row.GraphId,
                row.Participates,
            })
            .SingleOrDefaultAsync(cancellationToken);

        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.CommandText = """
        SELECT COUNT(*) FROM information_schema.REFERENTIAL_CONSTRAINTS
        WHERE CONSTRAINT_SCHEMA = DATABASE() AND TABLE_NAME = @table
        """;

        var parameter = command.CreateParameter();
        parameter.ParameterName = "table";
        parameter.DbType = DbType.String;
        parameter.Value = "GapJoinedEdges";
        command.Parameters.Add(parameter);
        var nativeForeignKeys = Convert.ToInt64(
            await command.ExecuteScalarAsync(cancellationToken),
            CultureInfo.InvariantCulture);

        return new PrincipalFacts(
            physical is not null,
            physical?.GraphId,
            physical?.Participates,
            nativeForeignKeys);
    }

    private static void AddLongParameter(
        DbCommand command,
        string name,
        long value
    )
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.DbType = DbType.Int64;
        parameter.Value = value;
        command.Parameters.Add(parameter);
    }

    private static async Task SeedProjectionAsync(
        QualificationContext context,
        CancellationToken cancellationToken
    )
    {
        await context.Database.EnsureCreatedAsync(cancellationToken);
        context.AddRange(new GapInstance { Id = 7 }, new GapInstance { Id = 99 }, new GapInstance { Id = 100 });

        for (var value = 1; value <= 7; value++)
        {
            var hostScope = value == 6
                ? 100L
                : 99L;

            context.Add(
                new ProjectedHost
                {
                    StorageId = 100 + value,
                    HostScope = hostScope,
                    PublicId = 900 + value,
                    TenantId = value == 4
                        ? 43
                        : 42,
                    Enabled = value != 3,
                    Allowed = value != 5,
                    SecondGraphMember = false,
                });

            context.Add(
                new Participation
                {
                    StorageId = value,
                    GraphId = 7,
                    Id = value,
                    HostScope = hostScope,
                    HostStorageId = 100 + value,
                });

            if (value is >= 2 and <= 6)
            {
                context.AddRange(
                    new ParticipationEdge
                    {
                        StorageId = value * 2,
                        GraphId = 7,
                        FromId = 1,
                        ToId = value,
                    },
                    new ParticipationEdge
                    {
                        StorageId = value * 2 + 1,
                        GraphId = 7,
                        FromId = value,
                        ToId = 7,
                    });
            }
        }

        await context.SaveChangesAsync(cancellationToken);
        context.ChangeTracker.Clear();
    }

    private static async Task SeedTenantsAsync(
        QualificationContext context,
        CancellationToken cancellationToken
    )
    {
        await context.Database.EnsureCreatedAsync(cancellationToken);
        context.Add(new GapInstance { Id = 7 });
        context.AddRange(
            new TenantNode
            {
                StorageId = 1,
                GraphId = 7,
                Id = 1,
                TenantId = 1,
                Enabled = true,
            },
            new TenantNode
            {
                StorageId = 2,
                GraphId = 7,
                Id = 2,
                TenantId = 1,
                Enabled = true,
            },
            new TenantNode
            {
                StorageId = 3,
                GraphId = 7,
                Id = 3,
                TenantId = 2,
                Enabled = true,
            },
            new TenantNode
            {
                StorageId = 4,
                GraphId = 7,
                Id = 4,
                TenantId = 2,
                Enabled = true,
            });

        context.AddRange(
            new TenantEdge
            {
                StorageId = 1,
                GraphId = 7,
                FromId = 1,
                ToId = 2,
                TenantId = 1,
                Enabled = false,
            },
            new TenantEdge
            {
                StorageId = 2,
                GraphId = 7,
                FromId = 3,
                ToId = 4,
                TenantId = 2,
                Enabled = true,
            });

        await context.SaveChangesAsync(cancellationToken);
        context.ChangeTracker.Clear();
    }

    private sealed record PrincipalFacts(
        bool Exists,
        long? GraphId,
        bool? Participates,
        long NativeForeignKeys
    );

    private sealed record RentalObservation(
        QualificationContext Context,
        DbContextId Rental,
        IModel Model,
        bool Visible,
        bool Hidden,
        bool Answer,
        string ExistenceSql,
        NativeCommandObservation[] Commands,
        int OpenReaders,
        bool SameTransaction
    );

    /// <summary>Declares ordinary host mappings once per context type and current mutable tenant parameters.</summary>
    public sealed class QualificationContext : DbContext
    {
        /// <summary>Uses the owned database's native provider options.</summary>
        public QualificationContext(
            DbContextOptions<QualificationContext> options
        ) : base(options) { }

        /// <summary>Gets or sets the host tenant before executing a rented context's queries.</summary>
        public long TenantId { get; set; }

        /// <summary>Gets or sets the current host flag before executing a rented context's queries.</summary>
        public bool IncludeDisabled { get; set; }

        /// <inheritdoc />
        protected override void OnModelCreating(
            ModelBuilder modelBuilder
        )
        {
            modelBuilder
                .Entity<GapInstance>()
                .ToTable("GapGraphs")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.Id);

            modelBuilder
                .Entity<GapInstance>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            ConfigureJoined(modelBuilder);
            ConfigureProjection(modelBuilder);
            ConfigureTenant(modelBuilder);
        }

        private static void ConfigureJoined(
            ModelBuilder model
        )
        {
            var node = model.Entity<JoinedPrincipal>();
            node
                .ToTable("GapJoinedPrincipals")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.StorageId);

            node
                .Property(row => row.StorageId)
                .ValueGeneratedNever();

            node
                .Property(row => row.PublicId)
                .ValueGeneratedNever();

            var edge = model.Entity<JoinedOriginal>();
            edge
                .ToTable("GapJoinedEdges")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.StorageId);

            edge
                .Property(row => row.StorageId)
                .ValueGeneratedNever();

            edge
                .HasOne(row => row.Source)
                .WithMany()
                .HasForeignKey(row => row.FromStorageId)
                .OnDelete(DeleteBehavior.Restrict);

            edge
                .HasOne(row => row.Target)
                .WithMany()
                .HasForeignKey(row => row.ToStorageId)
                .OnDelete(DeleteBehavior.Restrict);

            model.HasGraph<JoinedGraph>(graph =>
            {
                graph
                    .HasIdentity("native.gap.principal")
                    .IsDirected();

                graph.Instances<GapInstance>(source => source.HasGraphKey(row => row.Id));
                graph.Nodes<JoinedPrincipal>(source => source
                    .HasGraphKey(row => row.GraphId)
                    .HasNodeKey(row => row.PublicId)
                    .WhereSource(row => row.Participates));

                graph.Edges<JoinedOriginal>(source => source
                    .HasGraphKey(row => row.GraphId)
                    .HasSourceReference(row => row.Source)
                    .HasTargetReference(row => row.Target));
            });
        }

        private void ConfigureProjection(
            ModelBuilder model
        )
        {
            var host = model.Entity<ProjectedHost>();
            host
                .ToTable("GapProjectedHosts")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.StorageId);

            host
                .Property(row => row.StorageId)
                .ValueGeneratedNever();

            host.HasQueryFilter(row => row.TenantId == TenantId && row.Enabled);
            var node = model.Entity<Participation>();
            node
                .ToTable("GapParticipations")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.StorageId);

            node
                .Property(row => row.StorageId)
                .ValueGeneratedNever();

            node
                .Property(row => row.Id)
                .ValueGeneratedNever();

            node
                .HasOne(row => row.Host)
                .WithMany()
                .HasForeignKey(row => new
                {
                    row.HostScope,
                    row.HostStorageId,
                })
                .HasPrincipalKey(row => new
                {
                    row.HostScope,
                    row.StorageId,
                })
                .OnDelete(DeleteBehavior.Restrict);

            var edge = model.Entity<ParticipationEdge>();
            edge
                .ToTable("GapParticipationEdges")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.StorageId);

            edge
                .Property(row => row.StorageId)
                .ValueGeneratedNever();

            model.HasGraph<ParticipationGraph>(graph =>
            {
                graph
                    .HasIdentity("native.gap.projection")
                    .IsDirected();

                graph.Instances<GapInstance>(source => source.HasGraphKey(row => row.Id));
                graph.Nodes<Participation>(source => source
                    .HasGraphKey(row => row.GraphId)
                    .HasNodeKey(row => row.Id)
                    .HasEntity(row => row.Host));

                graph.Edges<ParticipationEdge>(source => source
                    .HasGraphKey(row => row.GraphId)
                    .HasSource(row => row.FromId)
                    .HasTarget(row => row.ToId));
            });

            model.HasGraph<ProjectedHostGraph>(graph =>
            {
                graph
                    .HasIdentity("native.gap.other-host")
                    .IsDirected();

                graph.Instances<GapInstance>(source => source.HasGraphKey(row => row.Id));
                graph.HostNodes<ProjectedHost>(source => source
                    .HasGraphKey(row => row.HostScope)
                    .HasNodeKey(row => row.PublicId)
                    .WhereSource(row => row.SecondGraphMember));
            });
        }

        private void ConfigureTenant(
            ModelBuilder model
        )
        {
            var node = model.Entity<TenantNode>();
            node
                .ToTable("GapTenantNodes")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.StorageId);

            node
                .Property(row => row.StorageId)
                .ValueGeneratedNever();

            node
                .Property(row => row.Id)
                .ValueGeneratedNever();

            node.HasQueryFilter("Tenant", row => row.TenantId == TenantId);
            node.HasQueryFilter("Enabled", row => row.Enabled || IncludeDisabled);
            var edge = model.Entity<TenantEdge>();
            edge
                .ToTable("GapTenantEdges")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.StorageId);

            edge
                .Property(row => row.StorageId)
                .ValueGeneratedNever();

            edge.HasQueryFilter("Tenant", row => row.TenantId == TenantId);
            edge.HasQueryFilter("Enabled", row => row.Enabled || IncludeDisabled);
            model.HasGraph<TenantGraph>(graph =>
            {
                graph
                    .HasIdentity("native.gap.pooled")
                    .IsDirected()
                    .AllowSelfEdges();

                graph.Instances<GapInstance>(source => source.HasGraphKey(row => row.Id));
                graph.Nodes<TenantNode>(source => source
                    .HasGraphKey(row => row.GraphId)
                    .HasNodeKey(row => row.Id));

                graph.Edges<TenantEdge>(source => source
                    .HasGraphKey(row => row.GraphId)
                    .HasSource(row => row.FromId)
                    .HasTarget(row => row.ToId));
            });
        }
    }

    /// <summary>Uses public Guid identities over existing long physical relationships.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class JoinedGraph : GraphAccess<long, Guid> { }

    /// <summary>Uses participation identities independently of their projected host scopes.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ParticipationGraph : GraphAccess<long, long> { }

    /// <summary>Selects a deliberately different graph population over projected hosts.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ProjectedHostGraph : GraphAccess<long, long> { }

    /// <summary>Uses host-filtered rows inside a genuinely pooled context.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class TenantGraph : GraphAccess<long, long> { }

    /// <summary>An existing host graph instance shared by the independent test definitions.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class GapInstance : INativeHostEntity
    {
        /// <summary>Gets or sets the complete graph identity.</summary>
        public long Id { get; set; }
    }

    /// <summary>A real long principal with a distinct public Guid and source-participation flag.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class JoinedPrincipal : INativeHostEntity
    {
        /// <summary>Gets or sets the physical principal identity.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the complete graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the canonical public node identity.</summary>
        public Guid PublicId { get; set; }

        /// <summary>Gets or sets this graph's population participation.</summary>
        public bool Participates { get; set; }
    }

    /// <summary>A physical host relationship whose endpoints retain their existing long FKs.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class JoinedOriginal : INativeHostEntity
    {
        /// <summary>Gets or sets the physical edge identity.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the complete graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the physical source FK.</summary>
        public long FromStorageId { get; set; }

        /// <summary>Gets or sets the physical target FK.</summary>
        public long ToStorageId { get; set; }

        /// <summary>Gets or sets the actual mapped source navigation.</summary>
        public JoinedPrincipal Source { get; set; } = null!;

        /// <summary>Gets or sets the actual mapped target navigation.</summary>
        public JoinedPrincipal Target { get; set; } = null!;
    }

    /// <summary>A host entity with its own scope/filter and separate membership in another graph.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ProjectedHost : INativeHostEntity
    {
        /// <summary>Gets or sets the physical host identity.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the host's independent scoped relationship component.</summary>
        public long HostScope { get; set; }

        /// <summary>Gets or sets the canonical identity used only by the other graph.</summary>
        public long PublicId { get; set; }

        /// <summary>Gets or sets the tenant consumed by the host EF filter.</summary>
        public long TenantId { get; set; }

        /// <summary>Gets or sets the flag consumed by the host EF filter.</summary>
        public bool Enabled { get; set; }

        /// <summary>Gets or sets the explicitly requested traversal-data value.</summary>
        public bool Allowed { get; set; }

        /// <summary>Gets or sets the unrelated graph's source-participation predicate value.</summary>
        public bool SecondGraphMember { get; set; }
    }

    /// <summary>A participation node whose required host navigation has independent scope positions.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Participation : INativeHostEntity
    {
        /// <summary>Gets or sets the physical participation identity.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the participation graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the participation node identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the host scope selected by the actual relationship.</summary>
        public long HostScope { get; set; }

        /// <summary>Gets or sets the physical host FK.</summary>
        public long HostStorageId { get; set; }

        /// <summary>Gets or sets the existing required host navigation.</summary>
        public ProjectedHost Host { get; set; } = null!;
    }

    /// <summary>A directed relationship between participation keys.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ParticipationEdge : INativeHostEntity
    {
        /// <summary>Gets or sets the physical edge identity.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the complete graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the canonical source.</summary>
        public long FromId { get; set; }

        /// <summary>Gets or sets the canonical target.</summary>
        public long ToId { get; set; }
    }

    /// <summary>A host node whose ordinary EF filters read the current pool rental's parameters.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class TenantNode : INativeHostEntity
    {
        /// <summary>Gets or sets the physical host identity.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the complete graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the canonical node identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the host tenant.</summary>
        public long TenantId { get; set; }

        /// <summary>Gets or sets the host-enabled flag.</summary>
        public bool Enabled { get; set; }
    }

    /// <summary>A directed host relationship filtered by the same current tenant and rental flag.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class TenantEdge : INativeHostEntity
    {
        /// <summary>Gets or sets the physical host identity.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the complete graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the canonical source.</summary>
        public long FromId { get; set; }

        /// <summary>Gets or sets the canonical target.</summary>
        public long ToId { get; set; }

        /// <summary>Gets or sets the host tenant.</summary>
        public long TenantId { get; set; }

        /// <summary>Gets or sets the host-enabled flag.</summary>
        public bool Enabled { get; set; }
    }
}
