namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Uses actual opaque auxiliary owner chains without inventing a principal population.</summary>
public sealed class GraphNativeAdmittedStageDomainTests
{
    private readonly GraphDatabaseFixture _fixture;

    public GraphNativeAdmittedStageDomainTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Includes every active child family and its real deeper descendant on both owned routes.</summary>
    public static TheoryData<string, string, bool> Cases
    {
        get
        {
            var cases = new TheoryData<string, string, bool>();
            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var kind in new[] { "window", "recurrence", "duration", "exception" })
                {
                    cases.Add(target.Alias, kind, false);
                    cases.Add(target.Alias, kind, true);
                }
            }

            return cases;
        }
    }

    /// <summary>Qualifies copied child fields and the full locator without inventing a lookup tuple.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task InstalledObserved_AdmittedAuxiliaryStage_HasRealSourceDomainsAndNoPrincipalIndex(
        string target,
        string kind,
        bool installed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, installed),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(AdmittedGraph));
        var entityType = kind switch
        {
            "window" => typeof(AdmittedWindow),
            "recurrence" => typeof(AdmittedRule),
            "duration" => typeof(AdmittedDuration),
            "exception" => typeof(AdmittedException),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };

        var source = binding.Descriptor.Sources.Single(item => item.Metadata.ClrType == entityType);
        var role = GraphSourceScope.OwnerRole(source);
        var layout = GraphWorksetDescriptor.AdmittedLayout(binding.Descriptor, source, role);
        Assert.True(GraphSourceScope.RequiresOwnerImage(binding.Descriptor, source));
        Assert.Equal(GraphObservedRelationPurpose.Admitted, layout.Purpose);
        Assert.Same(source, layout.Source);
        Assert.Same(role, layout.OwnerRole);
        Assert.Equal(source.OwnerPath, layout.Parent!.Path);
        Assert.Empty(layout.PrincipalKey);
        Assert.Empty(layout.CanonicalKey);
        Assert.Throws<GraphMappingException>(() => layout.DependentSource);
        Assert.Throws<GraphMappingException>(() => layout.Endpoint);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 8192 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        using var range = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            source.Metadata,
            new Dictionary<IProperty, object?>(),
            cancellationToken);

        MySqlGraphNativeColumnFacts.ProtectedColumns columns;
        using (var observation = frame.BeginNativeScalarObservation(cancellationToken))
        {
            columns = await MySqlGraphNativeColumnFacts.ReadProtectedAsync(
                frame,
                observation,
                binding,
                source,
                range.RequireLocator(frame, source.Metadata),
                layout
                    .Fields
                    .Select(field => field.Origin)
                    .ToArray(),
                cancellationToken);
        }

        using var protectedColumns = columns;
        MySqlGraphTemporaryWorkspace? workspace = null;
        MySqlGraphInstalledObservedClaim? claim = null;
        MySqlGraphNativeColumnFacts.StageDomains? domains = null;
        using var observed = database.Probe.Observe();

        // Act
        try
        {
            if (installed)
            {
                var storage = binding.Descriptor.Workset.InstalledObserved(layout);
                Assert.Null(storage.PrincipalIndex);
                Assert.Null(storage.CanonicalIndex);
                Assert.Same(storage.SourceIndex, Assert.Single(storage.Rows.GetIndexes()));
                Assert.False(storage.SourceIndex.IsUnique);
                claim = await MySqlGraphInstalledObservedClaim.CreatePendingAsync(
                    frame,
                    binding,
                    storage,
                    Guid.NewGuid(),
                    cancellationToken);

                domains = await MySqlGraphNativeColumnFacts.StageDomains.CreateInstalledAsync(
                    frame,
                    binding,
                    layout,
                    columns,
                    claim,
                    cancellationToken);
            }
            else
            {
                workspace = new MySqlGraphTemporaryWorkspace(
                    await MySqlGraphWorksetContext.BorrowAsync(frame, binding, cancellationToken));

                domains = await MySqlGraphNativeColumnFacts.StageDomains.CreateTemporaryAsync(
                    frame,
                    binding,
                    layout,
                    columns,
                    workspace,
                    "admitted",
                    cancellationToken);
            }

            layout.RequireDefinition(binding.Descriptor);
            domains.RequireCurrent(frame, binding, domains.Table, layout);
            var layoutFields = layout.Fields;

            // WHY: Verify staged native domains in the declared admitted field order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var fieldIndex = 0; fieldIndex < layoutFields.Count; fieldIndex++)
            {
                var field = layoutFields[fieldIndex];
                var actual = domains.RequireField(frame, binding, domains.Table, layout, field.Origin, field.Carrier);
                var original = columns.RequireSource(frame, binding.Descriptor, source, field.Origin);
                Assert.NotSame(original, actual);
                Assert.True(MySqlGraphNativeColumnFacts.SameRepresentation(original, actual));
                Assert.Equal(original.Nullable, actual.Nullable);
            }

            await RequireNativeIndexesAsync(context, domains.Table.Address, layout, installed, cancellationToken);
        }
        finally
        {
            if (workspace is not null)
            {
                await workspace.CleanupAsync(cancellationToken);
            }

            if (claim is not null)
            {
                await claim.DisposeAsync();
            }

            domains?.Dispose();
        }

        columns.Dispose();

        // WHY: Release range before the following parent proof/frame finalization (await
        // frame.CompleteAsync(cancellationToken);); otherwise retained child ownership changes the tested
        // completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        range.Dispose();
        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.All(database.Probe.Commands, command => Assert.Equal(0, command.OpenReadersAtStart));
        Assert.Empty(boundary.CleanupFailures);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Same(host, context.Database.CurrentTransaction);
    }

    private static async Task RequireNativeIndexesAsync(
        DbContext context,
        string address,
        GraphObservedRelationLayout layout,
        bool installed,
        CancellationToken cancellationToken
    )
    {
        var connection = Assert.IsType<MySqlConnection>(context.Database.GetDbConnection());
        await using var command = connection.CreateCommand();
        command.Transaction = Assert.IsType<MySqlTransaction>(context.Database.CurrentTransaction!.GetDbTransaction());
        command.CommandText = $$"""SHOW INDEX FROM {{address}}""";
        await using var native = Assert.IsType<MySqlDataReader>(await command.ExecuteReaderAsync(cancellationToken));
        var indexes = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        while (await native.ReadAsync(cancellationToken))
        {
            var name = native.GetString(2);
            if (!indexes.TryGetValue(name, out var fields))
            {
                fields = [];
                indexes.Add(name, fields);
            }

            Assert.Equal(fields.Count + 1, native.GetInt32(3));
            Assert.Equal(
                name == "PRIMARY" || !installed
                    ? 0
                    : 1,
                native.GetInt32(1));

            Assert.True(native.IsDBNull(7));
            fields.Add(native.GetString(4));
        }

        Assert.False(await native.NextResultAsync(cancellationToken));
        Assert.Equal(2, indexes.Count);
        Assert.Equal(new[] { layout.OperationId.Name, layout.Sequence.Name }, indexes["PRIMARY"]);
        var source = Assert.Single(indexes, item => item.Key != "PRIMARY");
        Assert.Equal(layout.PrimaryKey.Select(index => layout.Fields[index].Carrier.Name), source.Value);
    }

    private static void Configure(
        ModelBuilder model,
        bool installed
    )
    {
        model
            .HasCharSet("utf8mb4")
            .UseCollation("utf8mb4_bin");

        model
            .Entity<AdmittedNode>()
            .ToTable("AdmittedNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<AdmittedNode>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<AdmittedEdge>()
            .ToTable("AdmittedEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<AdmittedEdge>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<AdmittedEdge>()
            .Property(row => row.Kind)
            .HasMaxLength(16);

        model
            .Entity<AdmittedWindow>()
            .ToTable("AdmittedWindows")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<AdmittedWindow>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<AdmittedWindow>()
            .Property(row => row.Owner)
            .HasConversion(OwnerConverter())
            .HasMaxLength(96);

        model
            .Entity<AdmittedRule>()
            .ToTable("AdmittedRules")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<AdmittedRule>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<AdmittedRule>()
            .Property(row => row.Owner)
            .HasConversion(OwnerConverter())
            .HasMaxLength(96);

        model
            .Entity<AdmittedException>()
            .ToTable("AdmittedExceptions")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<AdmittedException>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<AdmittedDuration>()
            .ToTable("AdmittedDurations")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<AdmittedDuration>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<AdmittedDuration>()
            .Property(row => row.Owner)
            .HasConversion(OwnerConverter())
            .HasMaxLength(96);

        model
            .Entity<AdmittedDuration>()
            .Property(row => row.Kind)
            .HasConversion<byte>();

        model.HasGraph<AdmittedGraph>(graph =>
        {
            graph
                .HasIdentity("stage.admitted.domains")
                .IsMixed()
                .FixedInstance(7L);

            graph.HostNodes<AdmittedNode>(source => source.HasNodeKey(row => row.Id));
            graph.Edges<AdmittedEdge>(edge => edge
                .HasSource(row => row.From)
                .HasTarget(row => row.To)
                .HasKind(row => row.Kind, "outbound", "mutual")
                .Validity(validity => validity
                    .MultipleIntervals()
                    .Intervals<AdmittedWindow>(window => window
                        .HasEdgeKey(row => row.Owner)
                        .HasWindow(row => row.Start, row => row.End))
                    .Recurring<AdmittedRule>(rule => rule
                        .HasEdgeKey(row => row.Owner)
                        .HasRuleKey(row => row.RuleKey)
                        .OnClearDeleteRow()
                        .Read(row => new GraphRecurrence.UtcPeriodic(
                            new GraphTimeWindow(row.Start, row.End),
                            row.Period,
                            new GraphRecurrenceBounds(null, null, null)))
                        .Exceptions<AdmittedException>(window => window
                            .HasRuleKey(row => row.RuleKey)
                            .HasWindow(row => row.Start, row => row.End))))
                .Durations(
                    AdmittedGraph.Travel,
                    duration => duration.Segments<AdmittedDuration>(section => section
                        .HasEdgeKey(row => row.Owner)
                        .HasWindow(row => row.Start, row => row.End)
                        .HasKind(row => row.Kind)
                        .HasBaseDuration(row => row.Base)
                        .HasLinearOrigin(row => row.Origin)
                        .HasLinearRate(row => row.Change, row => row.Elapsed))));

            if (installed)
            {
                graph.UseInstalledWorksets("AdmittedStage");
            }
        });
    }

    private static ValueConverter<SimpleEdgeKey<long>, string> OwnerConverter() => new(
        value => GraphHostAuxiliaryParticipationTests.AtomicGraph.Encode(value),
        value => GraphHostAuxiliaryParticipationTests.AtomicGraph.Decode(value));

    /// <summary>Declares actual opaque simple-edge children and their admitted-image consumers.</summary>
    public sealed class AdmittedGraph : GraphAccess<long, long>
    {
        /// <summary>Names the actual duration-section owner role.</summary>
        public static readonly GraphDurations Travel = new("travel");
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class AdmittedNode : INativeHostEntity
    {
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class AdmittedEdge : INativeHostEntity
    {
        public long Id { get; set; }
        public long From { get; set; }
        public long To { get; set; }
        public string Kind { get; set; } = string.Empty;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class AdmittedWindow : INativeHostEntity
    {
        public long Id { get; set; }
        public SimpleEdgeKey<long> Owner { get; set; }
        public DateTime? Start { get; set; }
        public DateTime? End { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class AdmittedRule : INativeHostEntity
    {
        public long Id { get; set; }
        public SimpleEdgeKey<long> Owner { get; set; }
        public long RuleKey { get; set; }
        public DateTime Start { get; set; }
        public DateTime End { get; set; }
        public TimeSpan Period { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class AdmittedException : INativeHostEntity
    {
        public long Id { get; set; }
        public long RuleKey { get; set; }
        public DateTime? Start { get; set; }
        public DateTime? End { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class AdmittedDuration : INativeHostEntity
    {
        public long Id { get; set; }
        public SimpleEdgeKey<long> Owner { get; set; }
        public DateTime? Start { get; set; }
        public DateTime? End { get; set; }
        public GraphDurationSectionKind Kind { get; set; }
        public TimeSpan Base { get; set; }
        public DateTime Origin { get; set; }
        public long Change { get; set; }
        public long Elapsed { get; set; }
    }
}
