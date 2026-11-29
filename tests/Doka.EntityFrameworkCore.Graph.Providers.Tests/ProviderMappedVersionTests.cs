namespace Doka.Graph.Providers.Tests;

/// <summary>Checks mapped Host stamp successors independently of private Graph-generated tokens.</summary>
public sealed class ProviderMappedVersionTests
{
    private readonly ProviderDatabaseFixture _fixture;

    public ProviderMappedVersionTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    private static GraphData<LabelValue> LabelData { get; } = new("mapped-version-label");

    /// <summary>A missing Host generator cannot silently preserve the instance's earlier optimistic token.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ReplaceAsync_MappedInstance_RequiresARealSuccessorAfterAnActualGraphChange(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = database.CreateContext<MappedVersionContext<InstanceGraph>>(options =>
            new MappedVersionContext<InstanceGraph>(options));

        await InitializeAsync(host, database.Target, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var writer = host
            .Graph<InstanceGraph>()
            .InGraph(1L)
            .Structural()
            .Mutations();

        var original = await writer.ReadVersionAsync(cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => writer
            .Edge(11L)
            .WithData(LabelData)
            .ReplaceAsync(new LabelValue("changed"), cancellationToken));

        var label = await host
            .Set<VersionEdge>()
            .AsNoTracking()
            .Select(row => row.Label)
            .SingleAsync(cancellationToken);

        var revision = await host
            .Set<VersionInstance>()
            .AsNoTracking()
            .Select(row => row.Revision)
            .SingleAsync(cancellationToken);

        // Assert
        var rejection = Assert.IsType<GraphMutationRejectedException>(error);
        Assert.Equal(GraphMutationRejectionReason.StateInvariantViolation, rejection.Reason);
        Assert.NotNull(GraphFailures.Inspect(rejection));
        Assert.Equal("original", label);
        Assert.Equal(10L, revision);
        Assert.Equal(1L, original.Graph.Key);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>Verifies persisted instance successors produced by genuine native triggers.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ReplaceAsync_MappedInstance_AcceptsAnActualNativeSuccessorAndRejectsTheOldToken(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = database.CreateContext<MappedVersionContext<InstanceGraph>>(options =>
            new MappedVersionContext<InstanceGraph>(options));

        await InitializeAsync(host, database.Target, cancellationToken);
        await InstallTriggerAsync(
            host,
            database.Target,
            advanceOwner: false,
            changeIncarnation: false,
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var writer = host
            .Graph<InstanceGraph>()
            .InGraph(1L)
            .Structural()
            .Mutations();

        var original = await writer.ReadVersionAsync(cancellationToken);
        var before = await host
            .Set<VersionInstance>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        // Act
        var receipt = await writer
            .Edge(11L)
            .WithData(LabelData)
            .ReplaceAsync(new LabelValue("changed"), cancellationToken);

        var current = await writer.ReadVersionAsync(cancellationToken);
        var stale = await Record.ExceptionAsync(() => writer
            .IfVersion(original)
            .Edge(11L)
            .WithData(LabelData)
            .ReplaceAsync(new LabelValue("stale"), cancellationToken));

        var stored = await host
            .Set<VersionInstance>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        var label = await host
            .Set<VersionEdge>()
            .AsNoTracking()
            .Select(row => row.Label)
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphChangeOutcome.Changed, receipt.Outcome);
        Assert.Equal(11L, stored.Revision);
        Assert.Equal(before.Epoch, stored.Epoch);
        Assert.False(
            original
                .Export()
                .AsSpan()
                .SequenceEqual(current.Export()));

        Assert.Equal(
            GraphMutationRejectionReason.VersionConflict,
            Assert.IsType<GraphMutationRejectedException>(stale)
                .Reason);

        Assert.Equal("changed", label);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>Mapped edge versions require genuine successors just like mapped instance versions.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ReplaceAsync_MappedOwner_RejectsAChangeWithoutAHostGeneratedRevision(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = database.CreateContext<MappedVersionContext<OwnerGraph>>(options =>
            new MappedVersionContext<OwnerGraph>(options));

        await InitializeAsync(host, database.Target, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var edge = host
            .Graph<OwnerGraph>()
            .InGraph(1L)
            .Structural()
            .Mutations()
            .Edge(11L);

        var original = await edge.ReadVersionAsync(cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => edge
            .WithData(LabelData)
            .ReplaceAsync(new LabelValue("changed"), cancellationToken));

        var stored = await host
            .Set<VersionEdge>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(error)
                .Reason);

        Assert.Equal("original", stored.Label);
        Assert.Equal(7L, stored.Revision);
        Assert.Equal(11L, original.EdgeKey);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>Mapped owner tokens advance only from genuine native stored successors.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ReplaceAsync_MappedOwner_AcceptsNativeRevisionAdvancementAndPreservesIncarnation(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = database.CreateContext<MappedVersionContext<OwnerGraph>>(options =>
            new MappedVersionContext<OwnerGraph>(options));

        await InitializeAsync(host, database.Target, cancellationToken);
        await InstallTriggerAsync(
            host,
            database.Target,
            advanceOwner: true,
            changeIncarnation: false,
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var edge = host
            .Graph<OwnerGraph>()
            .InGraph(1L)
            .Structural()
            .Mutations()
            .Edge(11L);

        var original = await edge.ReadVersionAsync(cancellationToken);
        var before = await host
            .Set<VersionEdge>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        // Act
        var changed = await edge
            .WithData(LabelData)
            .ReplaceAsync(new LabelValue("changed"), cancellationToken);

        var current = await edge.ReadVersionAsync(cancellationToken);
        var stale = await Record.ExceptionAsync(() => edge
            .IfVersion(original)
            .WithData(LabelData)
            .ReplaceAsync(new LabelValue("stale"), cancellationToken));

        var stored = await host
            .Set<VersionEdge>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphChangeOutcome.Changed, changed.Outcome);
        Assert.Equal(8L, stored.Revision);
        Assert.Equal(before.Epoch, stored.Epoch);
        Assert.False(
            original
                .Export()
                .AsSpan()
                .SequenceEqual(current.Export()));

        Assert.Equal(
            GraphMutationRejectionReason.VersionConflict,
            Assert.IsType<GraphMutationRejectedException>(stale)
                .Reason);

        Assert.Equal("changed", stored.Label);
    }

    /// <summary>A revised stamp cannot authorize replacing a surviving graph instance's stable lifetime.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ReplaceAsync_MappedInstance_RejectsAChangedIncarnationEvenWhenItsRevisionAdvances(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = database.CreateContext<MappedVersionContext<InstanceGraph>>(options =>
            new MappedVersionContext<InstanceGraph>(options));

        await InitializeAsync(host, database.Target, cancellationToken);
        await InstallTriggerAsync(
            host,
            database.Target,
            advanceOwner: false,
            changeIncarnation: true,
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var writer = host
            .Graph<InstanceGraph>()
            .InGraph(1L)
            .Structural()
            .Mutations();

        var before = await host
            .Set<VersionInstance>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => writer
            .Edge(11L)
            .WithData(LabelData)
            .ReplaceAsync(new LabelValue("changed"), cancellationToken));

        var after = await host
            .Set<VersionInstance>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        var stored = await host
            .Set<VersionEdge>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(error)
                .Reason);

        Assert.Equal(before.Revision, after.Revision);
        Assert.Equal(before.Epoch, after.Epoch);
        Assert.Equal("original", stored.Label);
    }

    /// <summary>A mapped no-op requires no fabricated successor or Host revision write.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ReplaceAsync_MappedNoop_PreservesTheRealInstanceAndOwnerStamps(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = database.CreateContext<MappedVersionContext<OwnerGraph>>(options =>
            new MappedVersionContext<OwnerGraph>(options));

        await InitializeAsync(host, database.Target, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var edge = host
            .Graph<OwnerGraph>()
            .InGraph(1L)
            .Structural()
            .Mutations()
            .Edge(11L);

        var original = await edge.ReadVersionAsync(cancellationToken);

        // Act
        var receipt = await edge
            .WithData(LabelData)
            .ReplaceAsync(new LabelValue("original"), cancellationToken);

        var current = await edge.ReadVersionAsync(cancellationToken);
        var stored = await host
            .Set<VersionEdge>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphChangeOutcome.Unchanged, receipt.Outcome);
        Assert.Equal(original.Export(), current.Export());
        Assert.Equal(7L, stored.Revision);
    }

    /// <summary>A surviving mapped owner cannot exchange its incarnation while advancing a revision.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ReplaceAsync_MappedOwner_RejectsAChangedIncarnationEvenWithANativeRevisionSuccessor(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = database.CreateContext<MappedVersionContext<OwnerGraph>>(options =>
            new MappedVersionContext<OwnerGraph>(options));

        await InitializeAsync(host, database.Target, cancellationToken);
        await InstallTriggerAsync(
            host,
            database.Target,
            advanceOwner: true,
            changeIncarnation: false,
            cancellationToken,
            changeOwnerIncarnation: true);

        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var edge = host
            .Graph<OwnerGraph>()
            .InGraph(1L)
            .Structural()
            .Mutations()
            .Edge(11L);

        var before = await host
            .Set<VersionEdge>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => edge
            .WithData(LabelData)
            .ReplaceAsync(new LabelValue("changed"), cancellationToken));

        var after = await host
            .Set<VersionEdge>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(error)
                .Reason);

        Assert.Equal(before.Revision, after.Revision);
        Assert.Equal(before.Epoch, after.Epoch);
        Assert.Equal(before.Label, after.Label);
    }

    private static async Task InitializeAsync<TGraph>(
        MappedVersionContext<TGraph> host,
        ProviderTarget target,
        CancellationToken cancellationToken
    )
        where TGraph : GraphAccess<long, long, long>, new()
    {
        await host.Database.EnsureCreatedAsync(cancellationToken);
        var instances = Quote(target, "VersionInstances");
        var nodes = Quote(target, "VersionNodes");
        var edges = Quote(target, "VersionEdges");
        var id = Quote(target, "Id");
        var graph = Quote(target, "GraphId");
        var revision = Quote(target, "Revision");
        var epoch = Quote(target, "Epoch");
        var instanceEpoch = host.Model.FindEntityType(typeof(VersionInstance))!
            .FindProperty(nameof(VersionInstance.Epoch))!;

        var edgeEpoch = host.Model.FindEntityType(typeof(VersionEdge))!.FindProperty(nameof(VersionEdge.Epoch))!;
        var parameterName = host
            .GetService<ISqlGenerationHelper>()
            .GenerateParameterName("epoch");

        await host.Database.OpenConnectionAsync(cancellationToken);

        try
        {
            await ExecuteAsync(
                $$"""
                INSERT INTO {{instances}} ({{id}}, {{revision}},
                {{epoch}})
                VALUES (1, 10, {{parameterName}})
                """,
                instanceEpoch,
                Guid.Parse("aaaaaaaa-1111-2222-3333-444444444444"),
                cancellationToken
            );

            await ExecuteAsync(
                $$"""INSERT INTO {{nodes}} ({{id}}, {{graph}}) VALUES (1, 1), (2, 1)""",
                null,
                null,
                cancellationToken
            );

            await ExecuteAsync(
                $$"""
                INSERT INTO {{edges}} ({{id}}, {{graph}},
                {{Quote(target, "Source")}}, {{Quote(target, "Target")}}, {{Quote(target, "Label")}}, {{revision}},
                {{epoch}})
                VALUES (11, 1, 1, 2, 'original', 7, {{parameterName}})
                """,
                edgeEpoch,
                Guid.Parse("bbbbbbbb-1111-2222-3333-444444444444"),
                cancellationToken
            );
        }
        finally
        {
            await host.Database.CloseConnectionAsync();
        }

        return;

        async Task ExecuteAsync(
            string sql,
            IProperty? guidProperty,
            Guid? value,
            CancellationToken localCancellationToken
        )
        {
            // WHY: Seed identifiers are trusted native fixture names; GUID values use the actual EF wire mapping.
            await using var command = host
                .Database
                .GetDbConnection()
                .CreateCommand();

            command.CommandText = sql;

            if (guidProperty is not null)
            {
                command.Parameters.Add(
                    guidProperty
                        .GetRelationalTypeMapping()
                        .CreateParameter(
                            command,
                            "epoch",
                            value ?? throw new InvalidOperationException("The mapped GUID seed value is absent."),
                            false));
            }

            await command.ExecuteNonQueryAsync(localCancellationToken);
        }
    }

    private static async Task InstallTriggerAsync(
        DbContext host,
        ProviderTarget target,
        bool advanceOwner,
        bool changeIncarnation,
        CancellationToken cancellationToken,
        bool changeOwnerIncarnation = false
    )
    {
        var replacement = Guid.Parse("cccccccc-1111-2222-3333-444444444444");
        string sql;

        if (target.IsSqlite)
        {
            var owner = advanceOwner
                ? $$"""
                UPDATE "VersionEdges"
                SET "Revision" = OLD."Revision" + 1{{
                    (changeOwnerIncarnation
                        ? $$""", "Epoch" = '{{replacement:D}}'"""
                        : "")
                }}
                WHERE "Id" = NEW."Id";

                """
                : string.Empty;

            sql = $$"""
                CREATE TRIGGER "AdvanceGraphStamp" AFTER UPDATE OF "Label" ON "VersionEdges" BEGIN
                {{owner}}UPDATE "VersionInstances"
                SET "Revision" = "Revision" + 1{{
                    (changeIncarnation
                        ? $$"""
                        , "Epoch" = '{{
                            replacement
                                .ToString("D")
                                .ToUpperInvariant()
                        }}'
                        """
                        : "")
                }}
                WHERE "Id" = NEW."GraphId"; END
                """;
        }
        else if (target.IsPostgres)
        {
            var owner = advanceOwner
                ? $$"""
                UPDATE "VersionEdges"
                SET "Revision" = OLD."Revision" + 1{{
                    (changeOwnerIncarnation
                        ? $$""", "Epoch" = '{{replacement:D}}'"""
                        : "")
                }}
                WHERE "Id" = NEW."Id";

                """
                : string.Empty;

            sql = $$"""
                CREATE FUNCTION "AdvanceGraphStamp"() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN
                {{owner}}UPDATE "VersionInstances"
                SET "Revision" = "Revision" + 1{{
                    (changeIncarnation
                        ? $$""", "Epoch" = '{{replacement:D}}'::uuid"""
                        : "")
                }}
                WHERE "Id" = NEW."GraphId"; RETURN NULL; END $$; CREATE TRIGGER "AdvanceGraphStamp"
                AFTER UPDATE OF "Label" ON "VersionEdges" FOR EACH ROW EXECUTE FUNCTION
                "AdvanceGraphStamp"()
                """;
        }
        else
        {
            var owner = advanceOwner
                ? $$"""
                UPDATE e
                SET [Revision] = d.[Revision] + 1{{
                    (changeOwnerIncarnation
                        ? $$""", [Epoch] = '{{replacement:D}}'"""
                        : "")
                }}
                FROM [VersionEdges] e
                JOIN inserted i ON i.[Id] = e.[Id]
                JOIN deleted d ON d.[Id] = e.[Id];

                """
                : string.Empty;

            sql = $$"""
                CREATE TRIGGER [AdvanceGraphStamp] ON [VersionEdges] AFTER UPDATE AS BEGIN
                SET NOCOUNT ON; IF UPDATE([Label]) BEGIN {{owner}}UPDATE g
                SET [Revision] = g.[Revision] + 1{{
                    (changeIncarnation
                        ? $$""", [Epoch] = '{{replacement:D}}'"""
                        : "")
                }}
                FROM [VersionInstances] g
                JOIN inserted i ON i.[GraphId] = g.[Id]; END END
                """;
        }

        // WHY: Trigger bodies are trusted fixture DDL with native identifiers and literals, not interpolated data.
        await host.Database.OpenConnectionAsync(cancellationToken);

        try
        {
            await using var command = host
                .Database
                .GetDbConnection()
                .CreateCommand();

            command.CommandText = sql;
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        finally
        {
            await host.Database.CloseConnectionAsync();
        }
    }

    private static string Quote(
        ProviderTarget target,
        string name
    ) => target.IsSqlServer
        ? $$"""[{{name}}]"""
        : $$"""
        "{{name}}"
        """;

    private sealed record LabelValue(string Value);

    private sealed class MappedVersionContext<TGraph>
        : DbContext
        where TGraph : GraphAccess<long, long, long>, new()
    {
        public MappedVersionContext(
            DbContextOptions<MappedVersionContext<TGraph>> options
        )
            : base(options) { }

        protected override void OnModelCreating(
            ModelBuilder model
        )
        {
            model
                .Entity<VersionInstance>()
                .ToTable("VersionInstances")
                .HasKey(row => row.Id);

            model
                .Entity<VersionInstance>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            model
                .Entity<VersionNode>()
                .ToTable("VersionNodes")
                .HasKey(row => row.Id);

            model
                .Entity<VersionNode>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            model
                .Entity<VersionEdge>()
                .ToTable("VersionEdges")
                .HasKey(row => row.Id);

            model
                .Entity<VersionEdge>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            model
                .Entity<VersionEdge>()
                .Property(row => row.Label)
                .HasMaxLength(80);

            model.HasGraph<TGraph>(graph =>
            {
                graph
                    .IsDirected()
                    .IsMultigraph();

                graph.Instances<VersionInstance>(instance =>
                {
                    instance
                        .HasGraphKey(row => row.Id)
                        .HasIncarnation(row => row.Epoch);

                    if (typeof(TGraph) == typeof(InstanceGraph))
                    {
                        instance.HasVersion(row => row.Revision);
                    }
                });

                graph.Nodes<VersionNode>(node => node
                    .HasGraphKey(row => row.GraphId)
                    .HasNodeKey(row => row.Id));

                graph.Edges<VersionEdge>(edge =>
                {
                    edge
                        .HasGraphKey(row => row.GraphId)
                        .HasEdgeKey(row => row.Id)
                        .HasSource(row => row.Source)
                        .HasTarget(row => row.Target)
                        .HasData(LabelData, data => data.Map(value => value.Value, row => row.Label));

                    if (typeof(TGraph) == typeof(OwnerGraph))
                    {
                        edge
                            .HasVersion(row => row.Revision)
                            .HasIncarnation(row => row.Epoch);
                    }
                });
            });
        }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class InstanceGraph : GraphAccess<long, long, long>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class OwnerGraph : GraphAccess<long, long, long>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class VersionInstance
    {
        public long Id { get; set; }
        public long Revision { get; set; }
        public Guid Epoch { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class VersionNode
    {
        public long Id { get; set; }
        public long GraphId { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class VersionEdge
    {
        public long Id { get; set; }
        public long GraphId { get; set; }
        public long Source { get; set; }
        public long Target { get; set; }
        public string Label { get; set; } = string.Empty;
        public long Revision { get; set; }
        public Guid Epoch { get; set; }
    }
}
