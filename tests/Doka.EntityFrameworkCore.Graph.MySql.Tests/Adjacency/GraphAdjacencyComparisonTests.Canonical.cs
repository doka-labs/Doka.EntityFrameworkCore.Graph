namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphAdjacencyComparisonTests
{
    /// <summary>Separates a complete native original signature from the complete directed pair guard.</summary>
    public static TheoryData<string, string, bool> CanonicalSignatureLayouts
    {
        get
        {
            var cases = new TheoryData<string, string, bool>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var target = 0; target < targets.Count; target++)
            {
                foreach (var layout in new[] { "canonical-original", "directed-pair-guard" })
                {
                    cases.Add(targets[target].Alias, layout, false);
                    cases.Add(targets[target].Alias, layout, true);
                }
            }

            return cases;
        }
    }

    /// <summary>Compares protected reverse/self identity while preserving native Unicode alias equality.</summary>
    [Theory(Explicit = true)]
    [Trait("Lane", "Comparison")]
    [MemberData(nameof(CanonicalSignatureLayouts))]
    public async Task MeasureAsync_CanonicalOriginalSignatureAndDirectedPairGuard_PreserveTheSameSimpleIdentity(
        string target,
        string layout,
        bool self
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var stages = new List<NativeOperationMeasurement>();
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            model => ConfigureCanonicalSignature(model, layout),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        await SeedCanonicalSignatureAsync(context, cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = context
            .Graph<CanonicalSignatureGraph>()
            .InGraph(7L);

        var from = new NativeCode("r\u00e9sum\u00e9 ");
        var to = self
            ? new NativeCode("RESUME")
            : new NativeCode("target");

        using var observation = database.Probe.Observe();

        // Act
        if (layout is "directed-pair-guard")
        {
            await MeasureAsync(
                "initial-build",
                context,
                database,
                stages,
                async operationCancellationToken =>
                {
                    await graph.RebuildAsync(operationCancellationToken);
                    return true;
                },
                operationCancellationToken: cancellationToken);
        }

        var first = await MeasureAsync(
            "forward-create",
            context,
            database,
            stages,
            operationCancellationToken => graph
                .Mutations()
                .AddEdgeAsync(from, to, operationCancellationToken),
            operationCancellationToken: cancellationToken);

        var reversed = await MeasureAsync(
            "reversed-ensure",
            context,
            database,
            stages,
            operationCancellationToken => graph
                .Mutations()
                .AddEdgeAsync(to, new NativeCode("RESUME"), operationCancellationToken),
            operationCancellationToken: cancellationToken);

        var path = await MeasureAsync(
            "reverse-read",
            context,
            database,
            stages,
            operationCancellationToken => graph
                .PathsBetween(to, from)
                .ShortestAsync(operationCancellationToken),
            operationCancellationToken: cancellationToken);

        var original = await context
            .Set<CanonicalSignatureOriginal>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        var storage = await StorageAsync(context, cancellationToken);
        var indexes = await IndexesAsync(context, cancellationToken);
        var commands = database.Probe.Commands;
        var removed = await MeasureAsync(
            "reverse-remove",
            context,
            database,
            stages,
            operationCancellationToken => graph
                .Mutations()
                .Edge(to, from)
                .RemoveAsync(operationCancellationToken),
            operationCancellationToken: cancellationToken);

        var countAfter = await context
            .Set<CanonicalSignatureOriginal>()
            .LongCountAsync(cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        _output.WriteLine(
            "CANONICAL_SIGNATURE_COMPARISON "
            + JsonSerializer.Serialize(
                new
                {
                    Target = target,
                    Server = database.ServerFacts.Version,
                    Layout = layout,
                    Self = self,
                    Seed = "native-unicode-canonical-signature-v1",
                    Stages = stages,
                    Storage = storage,
                    Indexes = indexes,
                    Protection = "existing Graph protected writer retained in both layouts",
                    Signature = "full generated LEAST/ GREATEST endpoint columns; native utf8mb4_unicode_ci equality",
                    MaintenanceBoundary = "canonical Host columns/index versus scoped adjacency header/generation/arcs",
                }));

        // Assert
        Assert.Equal(GraphAddOutcome.Added, first.Outcome);
        Assert.Equal(GraphAddOutcome.AlreadyPresent, reversed.Outcome);
        Assert.Equal(original.From, first.Edge.Source);
        Assert.Equal(original.To, first.Edge.Target);
        Assert.Equal(first.Edge.Source, reversed.Edge.Source);
        Assert.Equal(first.Edge.Target, reversed.Edge.Target);
        Assert.Equal(
            self
                ? 0
                : 1,
            path.Path?.Count);

        Assert.Equal(GraphRemoveOutcome.Removed, removed.Outcome);
        Assert.Equal(0, countAfter);
        Assert.Equal(
            layout is "canonical-original",
            indexes.Any(index =>
                index is { Table: "CanonicalSignatureOriginals", Index: "UX_CanonicalSignature", Unique: true }));

        Assert.All(indexes, index => Assert.Null(index.PrefixLength));
        Assert.Equal(
            layout is "directed-pair-guard",
            commands.Any(command => command.Kind == "reader"
                && command.Sql.Contains("CanonicalPair", StringComparison.Ordinal)));

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Proves native rejection of a reversed EF original independently of Graph deduplication.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task
        SaveGraphHostChangesAsync_CanonicalNativeConstraint_RejectsReversedEfOriginalsIndependentlyOfGraphDedup(
            string target
        )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            model => ConfigureCanonicalSignature(model, "canonical-original"),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var setup = database.CreateContext();
        await setup.Database.OpenConnectionAsync(cancellationToken);
        await SeedCanonicalSignatureAsync(setup, cancellationToken);
        setup.Add(
            new CanonicalSignatureOriginal
            {
                GraphId = 7,
                From = new NativeCode("r\u00e9sum\u00e9 "),
                To = new NativeCode("target"),
            });

        await setup.SaveGraphHostChangesAsync(
            setup.SaveChangesAsync,
            cancellationToken);

        await using var contender = database.CreateContext();
        contender.Add(
            new CanonicalSignatureOriginal
            {
                GraphId = 7,
                From = new NativeCode("TARGET"),
                To = new NativeCode("RESUME"),
            });

        // Act
        var failure = await Record.ExceptionAsync(() => contender.SaveGraphHostChangesAsync(

            // WHY: The awaited Host save and comparison callback finish before this test disposes the context.
            // ReSharper disable once AccessToDisposedClosure
            contender.SaveChangesAsync,
            cancellationToken));

        var rows = await setup
            .Set<CanonicalSignatureOriginal>()
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        // Assert
        var update = Assert.IsType<DbUpdateException>(failure);
        Assert.Equal(
            1062,
            Assert.IsType<MySqlException>(update.InnerException)
                .Number);

        var row = Assert.Single(rows);
        Assert.Equal(new NativeCode("r\u00e9sum\u00e9 "), row.From);
        Assert.Equal(new NativeCode("target"), row.To);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    private static async Task SeedCanonicalSignatureAsync(
        NativeContext context,
        CancellationToken cancellationToken
    )
    {
        await context.Database.ExecuteSqlRawAsync(
            "INSERT INTO `WidePhysicalInstances` (`Id`) VALUES (7)",
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            "INSERT INTO `WidePhysicalNodes` (`GraphId`,`Id`) VALUES (7,'r\u00e9sum\u00e9 '),(7,'target')",
            cancellationToken);
    }

    private static void ConfigureCanonicalSignature(
        ModelBuilder model,
        string layout
    )
    {
        model
            .Entity<WidePhysicalInstance>()
            .ToTable("WidePhysicalInstances")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<WidePhysicalInstance>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        var node = model
            .Entity<WidePhysicalNode>()
            .ToTable("WidePhysicalNodes")
            .UseStorageEngine("InnoDB");

        node.HasKey(row => new
        {
            row.GraphId,
            row.Id,
        });

        node
            .Property(row => row.Id)
            .HasConversion<NativeCodeConverter>()
            .HasMaxLength(160)
            .UseCollation("utf8mb4_unicode_ci")
            .ValueGeneratedNever();

        var original = model
            .Entity<CanonicalSignatureOriginal>()
            .ToTable("CanonicalSignatureOriginals")
            .UseStorageEngine("InnoDB");

        original.HasKey(row => row.Id);
        original
            .Property(row => row.From)
            .HasConversion<NativeCodeConverter>()
            .HasMaxLength(160)
            .UseCollation("utf8mb4_unicode_ci");

        original
            .Property(row => row.To)
            .HasConversion<NativeCodeConverter>()
            .HasMaxLength(160)
            .UseCollation("utf8mb4_unicode_ci");

        if (layout is "canonical-original")
        {
            // WHY: Native comparison, complete values and native unique equality define one signature.
            // Client ordinal sorting or prefix/hash signatures would change the declared Host identity.
            original
                .Property<string>("Low")
                .HasMaxLength(160)
                .UseCollation("utf8mb4_unicode_ci")
                .HasComputedColumnSql("LEAST(`From`,`To`)", stored: true);

            original
                .Property<string>("High")
                .HasMaxLength(160)
                .UseCollation("utf8mb4_unicode_ci")
                .HasComputedColumnSql("GREATEST(`From`,`To`)", stored: true);

            original
                .HasIndex("GraphId", "Low", "High")
                .IsUnique()
                .HasDatabaseName("UX_CanonicalSignature");
        }

        model.HasGraph<CanonicalSignatureGraph>(graph =>
        {
            graph
                .IsUndirected()
                .AllowSelfEdges();

            graph.Instances<WidePhysicalInstance>(source => source.HasGraphKey(row => row.Id));
            graph.Nodes<WidePhysicalNode>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.Edges<CanonicalSignatureOriginal>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasSource(row => row.From)
                .HasTarget(row => row.To));

            if (layout is "directed-pair-guard")
            {
                graph.Adjacency(adjacency => adjacency.ToTables("CanonicalPair"));
            }
        });
    }

    /// <summary>Uses one canonical native signature or the maintained pair guard for the same simple graph.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CanonicalSignatureGraph : GraphAccess<long, NativeCode>;

    /// <summary>Supplies a real original retaining its stored orientation independently of its signature.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CanonicalSignatureOriginal : INativeHostEntity
    {
        /// <summary>Gets or sets the existing generated physical locator.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the complete Host graph coordinate.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the stored original source.</summary>
        public NativeCode From { get; set; }

        /// <summary>Gets or sets the stored original target.</summary>
        public NativeCode To { get; set; }
    }
}
