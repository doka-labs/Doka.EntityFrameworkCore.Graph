namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Exercises explicit auxiliary coverage and actual old/current canonical owner inputs.</summary>
public sealed class GraphHostAuxiliaryProofTests
{
    private readonly GraphDatabaseFixture _fixture;

    /// <summary>Initializes the service with the borrowed Host context.</summary>
    /// <param name="fixture">Owns isolated databases on the selected native Testcontainers servers.</param>
    public GraphHostAuxiliaryProofTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Uses each selected native profile for owner-absence and multiple-domain cases.</summary>
    public static TheoryData<string> Targets => GraphHostProofSaveTests.Targets;

    /// <summary>Combines each selected server with own-column and declared-parent scope layouts.</summary>
    public static TheoryData<string, bool> Scopes
    {
        get
        {
            var values = new TheoryData<string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                values.Add(target.Alias, true);
                values.Add(target.Alias, false);
            }

            return values;
        }
    }

    /// <summary>Exercises every explicitly declared auxiliary family under both scope layouts.</summary>
    public static TheoryData<string, bool, string> Families
    {
        get
        {
            var values = new TheoryData<string, bool, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var ownScope in new[] { true, false })
                {
                    values.Add(target.Alias, ownScope, "window");
                    values.Add(target.Alias, ownScope, "recurrence");
                    values.Add(target.Alias, ownScope, "duration");
                }
            }

            return values;
        }
    }

    /// <summary>Exercises malformed reconstructed ownership independently of actual native data.</summary>
    public static TheoryData<string, string> BrokenOwners
    {
        get
        {
            var values = new TheoryData<string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                values.Add(target.Alias, "missing");
                values.Add(target.Alias, "cycle");
                values.Add(target.Alias, "owner-role");
            }

            return values;
        }
    }

    /// <summary>Resolves each exact declared kind once and preserves actual child property aliases.</summary>
    [Theory]
    [MemberData(nameof(Scopes))]
    public async Task Create_ExactAuxiliaryCoverage_UsesOneActualModelAndItsOwnInputCoordinates(
        string target,
        bool ownScope
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, ownScope, includeAuxiliary: true),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();

        // Act
        var binding = GraphBinding.Create(context, typeof(AuxiliaryGraph));
        var proof = binding.Descriptor.HostReadProofs.Single();
        var index = GraphModelMapping.GetHostProofIndex(context.Model);
        var auxiliary = binding
            .Descriptor
            .Sources
            .Where(source => GraphSourceScope.IsAuxiliary(source.Kind))
            .ToArray();

        var reconstructed = binding.Descriptor.Rebind(context.Model);
        var reconstructedIndex = GraphHostProofModelIndex.Create([reconstructed]);

        // Assert
        Assert.Equal(5, proof.SourcePaths.Count);
        Assert.Equal(3, auxiliary.Length);

        foreach (var source in auxiliary)
        {
            Assert.Contains(source.Path, proof.SourcePaths);
            var selection = index.Find(source.Metadata);
            var domain = Assert.Single(
                Assert.IsType<GraphHostProofEntitySelection>(selection)
                    .DomainBindings);

            Assert.Same(source, domain.Source);
            Assert.Equal(!ownScope, domain.RequiresOwnerResolution);
            Assert.Same(
                binding.Descriptor.Sources.Single(parent => parent.Kind is GraphSourceKind.Edge),
                domain.SourceScope[^1]);

            Assert.Same(
                ownScope
                    ? source.GraphKey
                    : GraphSourceScope.OwnerRole(source)
                        .KeyBinding,
                domain.InputKey);

            Assert.All(
                domain.InputKey.Properties,
                property => Assert.True(
                    domain.Properties.ContainsKey(property.Metadata)));

            var rebound = reconstructed.Sources.Single(candidate => candidate.Path == source.Path);
            var reboundSelection = Assert.IsType<GraphHostProofEntitySelection>(
                reconstructedIndex.Find(rebound.Metadata));

            var reboundDomain = Assert.Single(reboundSelection.DomainBindings);
            Assert.Same(rebound, reboundDomain.Source);
            Assert.Equal(domain.RequiresOwnerResolution, reboundDomain.RequiresOwnerResolution);
            Assert.Equal(domain.InputKey.CanonicalType, reboundDomain.InputKey.CanonicalType);
            Assert.Equal(
                domain.InputKey.Properties.Select(property => property.Metadata),
                reboundDomain.InputKey.Properties.Select(property => property.Metadata));
        }

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Rejects a reconstructed child whose actual parent chain or canonical owner role was lost.</summary>
    [Theory]
    [MemberData(nameof(BrokenOwners))]
    public async Task Constructor_ReconstructedAuxiliaryCoverage_CannotReplaceItsDeclaredParent(
        string target,
        string fault
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, ownScope: false, includeAuxiliary: true),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        var descriptor = GraphBinding.Create(context, typeof(AuxiliaryGraph))
            .Descriptor;

        var source = descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Window);
        var parentPath = fault switch
        {
            "missing" => "not-an-actual-owner",
            "cycle" => source.Path,
            "owner-role" => source.OwnerPath,
            _ => throw new InvalidOperationException("The ownership fixture is unknown."),
        };

        var role = GraphSourceScope.OwnerRole(source);
        var roles = fault is "owner-role"
            ? source
                .Roles
                .Where(candidate => !ReferenceEquals(candidate, role))
                .ToArray()
            : source.Roles;

        var changed = new GraphSourceDescriptor(
            source.Path,
            source.Metadata,
            source.Kind,
            source.GraphOwned,
            parentPath,
            source.GraphKey,
            source.Key,
            source.SourceKey,
            source.TargetKey,
            source.EdgeKind,
            source.Order,
            roles,
            source.PrivateProofs,
            source.CreationProperties);

        var sources = descriptor
            .Sources
            .Select(candidate => ReferenceEquals(candidate, source)
                ? changed
                : candidate)
            .ToArray();

        // Act
        var failure = Record.Exception(() =>
        {
            _ = new GraphModelDescriptor(
                descriptor.AccessType,
                descriptor.Identity,
                descriptor.Rules,
                descriptor.GraphKeyType,
                descriptor.NodeKeyType,
                descriptor.EdgeKeyType,
                descriptor.FixedInstanceKey,
                sources,
                descriptor.PrivateInstanceProofs,
                descriptor.NativeFacts,
                descriptor.TimePolicy,
                descriptor.TimeConverter,
                descriptor.HasOpaqueTimeConverter,
                descriptor.IntegrityObligations,
                descriptor.Adjacency,
                descriptor.HostReadProofs,
                descriptor.StorageShape,
                descriptor.StorageChecks);
        });

        // Assert
        Assert.Equal(
            GraphMappingFailureReason.InvalidManifest,
            Assert.IsType<GraphMappingException>(failure)
                .Reason);

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Freezes old and new owner coordinates before any native domain lookup or Host callback.</summary>
    [Theory]
    [MemberData(nameof(Scopes))]
    public async Task CaptureEntries_OriginalAndProposedAuxiliaryInputs_StayFrozenAfterTrackerValuesMove(
        string target,
        bool ownScope
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, ownScope, includeAuxiliary: true),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        var window = new AuxiliaryWindow
        {
            Id = 101,
            GraphId = 7,
            EdgeId = 11,
        };

        context.Attach(window);
        window.GraphId = 8;
        window.EdgeId = 22;
        var binding = GraphBinding.Create(context, typeof(AuxiliaryGraph));
        var execution = new GraphExecutionScope(binding.QueryOptions, cancellationToken);
        using var plan = GraphHostMutationPlan.Create(context, execution);

        // Act
        plan.CaptureEntries();
        window.GraphId = 9;
        window.EdgeId = 33;
        var original = plan.Domains.Single(domain => domain.IsOriginal);
        var proposed = plan.Domains.Single(domain => !domain.IsOriginal);

        // Assert
        Assert.Equal(
            ownScope
                ? 7L
                : 11L,
            Assert.Single(original.Components));

        Assert.Equal(
            ownScope
                ? 8L
                : 22L,
            Assert.Single(proposed.Components));

        Assert.Equal(!ownScope, original.Binding.RequiresOwnerResolution);
        Assert.Equal(!ownScope, proposed.Binding.RequiresOwnerResolution);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Does not silently extend an edge proof to any of its configured child sources.</summary>
    [Theory]
    [MemberData(nameof(Scopes))]
    public async Task Create_ParentCoverage_DoesNotInheritAnyAuxiliarySource(
        string target,
        bool ownScope
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, ownScope, includeAuxiliary: false),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();

        // Act
        var binding = GraphBinding.Create(context, typeof(AuxiliaryGraph));
        var proof = binding.Descriptor.HostReadProofs.Single();

        // Assert
        Assert.Equal(2, proof.SourcePaths.Count);
        Assert.DoesNotContain(
            binding.Descriptor.Sources.Where(source => GraphSourceScope.IsAuxiliary(source.Kind)),
            source => proof.SourcePaths.Contains(source.Path, StringComparer.Ordinal));

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Persists the actual selected child effect under a genuine Host-owned opaque successor.</summary>
    [Theory]
    [MemberData(nameof(Families))]
    public async Task
        SaveGraphHostChangesAsync_ExplicitAuxiliary_SavesUseTheParentDomainAndVerifyTheActualSelectedEffect(
            string target,
            bool ownScope,
            string family
        )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, ownScope, includeAuxiliary: true),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await SeedAsync(context, cancellationToken);
        await using var host =
            await context.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var owner = await context
            .Set<AuxiliaryInstance>()
            .SingleAsync(cancellationToken);

        owner.Version = "successor-owned-by-host";

        switch (family)
        {
            case "window":
                (await context
                        .Set<AuxiliaryWindow>()
                        .SingleAsync(cancellationToken)).Start =
                    new DateTime(
                        2026,
                        1,
                        2,
                        0,
                        0,
                        0,
                        DateTimeKind.Utc);

                break;
            case "recurrence":
                (await context
                    .Set<AuxiliaryRecurrence>()
                    .SingleAsync(cancellationToken)).PeriodTicks = TimeSpan.TicksPerDay * 2;

                break;
            case "duration":
                (await context
                    .Set<AuxiliaryDuration>()
                    .SingleAsync(cancellationToken)).Duration = TimeSpan.FromMinutes(2);

                break;
            default:
                throw new InvalidOperationException("The auxiliary native scenario is unknown.");
        }

        // Act
        var saved = await context.SaveGraphHostChangesAsync(context.SaveChangesAsync, cancellationToken);
        var actual = await context
            .Set<AuxiliaryInstance>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(2, saved);
        Assert.Equal("successor-owned-by-host", actual.Version);
        Assert.Equal(1001L, actual.Incarnation);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Closes both actual graph owners before moving a child, including an inherited scope.</summary>
    [Theory]
    [MemberData(nameof(Scopes))]
    public async Task SaveGraphHostChangesAsync_AuxiliaryOwner_MovesProtectAndAdvanceBothActualCanonicalGraphDomains(
        string target,
        bool ownScope
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, ownScope, includeAuxiliary: true),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await SeedAsync(context, cancellationToken);
        await SeedOtherGraphAsync(context, 22L, cancellationToken);
        await using var host =
            await context.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var owners = await context
            .Set<AuxiliaryInstance>()
            .ToArrayAsync(cancellationToken);

        owners.Single(owner => owner.Id == 7)
            .Version = "old-domain-host-successor";

        owners.Single(owner => owner.Id == 8)
            .Version = "new-domain-host-successor";

        var child = await context
            .Set<AuxiliaryWindow>()
            .SingleAsync(cancellationToken);

        child.GraphId = 8;
        child.EdgeId = 22;

        // Act
        var saved = await context.SaveGraphHostChangesAsync(context.SaveChangesAsync, cancellationToken);
        var actual = await context
            .Set<AuxiliaryWindow>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        var stamps = await context
            .Set<AuxiliaryInstance>()
            .AsNoTracking()
            .ToArrayAsync(cancellationToken);

        // Assert
        Assert.Equal(3, saved);
        Assert.Equal(8L, actual.GraphId);
        Assert.Equal(22L, actual.EdgeId);
        Assert.Equal(
            "old-domain-host-successor",
            stamps.Single(owner => owner.Id == 7)
                .Version);

        Assert.Equal(
            "new-domain-host-successor",
            stamps.Single(owner => owner.Id == 8)
                .Version);

        Assert.Equal(
            1001L,
            stamps.Single(owner => owner.Id == 7)
                .Incarnation);

        Assert.Equal(
            2001L,
            stamps.Single(owner => owner.Id == 8)
                .Incarnation);

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>
    /// Rejects a child move when the target domain lacks a real Host successor and restores the unit.
    /// </summary>
    [Theory]
    [MemberData(nameof(Scopes))]
    public async Task SaveGraphHostChangesAsync_MissingTargetSuccessor_CannotPublishACrossDomainAuxiliaryMove(
        string target,
        bool ownScope
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, ownScope, includeAuxiliary: true),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await SeedAsync(context, cancellationToken);
        await SeedOtherGraphAsync(context, 22L, cancellationToken);
        await using var host =
            await context.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var owner = await context
            .Set<AuxiliaryInstance>()
            .SingleAsync(value => value.Id == 7, cancellationToken);

        owner.Version = "old-domain-host-successor";
        var child = await context
            .Set<AuxiliaryWindow>()
            .SingleAsync(cancellationToken);

        child.GraphId = 8;
        child.EdgeId = 22;

        // Act
        var failure = await Record.ExceptionAsync(() =>
            context.SaveGraphHostChangesAsync(context.SaveChangesAsync, cancellationToken));

        var actual = await context
            .Set<AuxiliaryWindow>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        var stamps = await context
            .Set<AuxiliaryInstance>()
            .AsNoTracking()
            .ToArrayAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.Equal(
            GraphRollbackDisposition.ScopeRolledBackHostUsable,
            GraphFailures.Inspect(failure)
                ?.Disposition);

        Assert.Equal(7L, actual.GraphId);
        Assert.Equal(11L, actual.EdgeId);
        Assert.Equal(
            "initial-owned-by-host",
            stamps.Single(value => value.Id == 7)
                .Version);

        Assert.Equal(
            "other-initial-owned-by-host",
            stamps.Single(value => value.Id == 8)
                .Version);

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>An actual complete owner absence does not invent a graph domain or require a fake stamp.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task SaveGraphHostChangesAsync_AnUnownedAuxiliaryRow_UsesRealNativeAbsenceWithoutMintingABaseline(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, ownScope: false, includeAuxiliary: true),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await SeedAsync(context, cancellationToken);
        await context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO `AuxProofWindows` (`Id`,`GraphId`,`EdgeId`,`Start`,`End`)
            VALUES (999,7,99,'2026-01-01','2026-01-03')
            """,
            cancellationToken);

        await using var host =
            await context.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var child = await context
            .Set<AuxiliaryWindow>()
            .SingleAsync(value => value.Id == 999, cancellationToken);

        child.Start = new DateTime(
            2026,
            1,
            2,
            0,
            0,
            0,
            DateTimeKind.Utc);

        // Act
        var saved = await context.SaveGraphHostChangesAsync(context.SaveChangesAsync, cancellationToken);
        var actual = await context
            .Set<AuxiliaryWindow>()
            .AsNoTracking()
            .SingleAsync(value => value.Id == 999, cancellationToken);

        var owner = await context
            .Set<AuxiliaryInstance>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(1, saved);
        Assert.Equal(child.Start, actual.Start);
        Assert.Equal("initial-owned-by-host", owner.Version);
        Assert.Equal(1001L, owner.Incarnation);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>A nonunique cross-graph logical owner is resolved to every actual native domain.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task SaveGraphHostChangesAsync_OneAuxiliaryOwner_CanRequireRealSuccessorsInMultipleGraphInstances(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, ownScope: false, includeAuxiliary: true),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await SeedAsync(context, cancellationToken);
        await SeedOtherGraphAsync(context, 11L, cancellationToken);
        await using var host =
            await context.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var owners = await context
            .Set<AuxiliaryInstance>()
            .ToArrayAsync(cancellationToken);

        owners.Single(owner => owner.Id == 7)
            .Version = "first-domain-host-successor";

        owners.Single(owner => owner.Id == 8)
            .Version = "second-domain-host-successor";

        var child = await context
            .Set<AuxiliaryWindow>()
            .SingleAsync(cancellationToken);

        child.Start = new DateTime(
            2026,
            1,
            2,
            0,
            0,
            0,
            DateTimeKind.Utc);

        // Act
        var saved = await context.SaveGraphHostChangesAsync(context.SaveChangesAsync, cancellationToken);
        var actual = await context
            .Set<AuxiliaryWindow>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        var stamps = await context
            .Set<AuxiliaryInstance>()
            .AsNoTracking()
            .ToArrayAsync(cancellationToken);

        // Assert
        Assert.Equal(3, saved);
        Assert.Equal(11L, actual.EdgeId);
        Assert.Equal(child.Start, actual.Start);
        Assert.Equal(
            "first-domain-host-successor",
            stamps.Single(owner => owner.Id == 7)
                .Version);

        Assert.Equal(
            "second-domain-host-successor",
            stamps.Single(owner => owner.Id == 8)
                .Version);

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Does not let a first matching parent hide a second graph affected by the same child.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task SaveGraphHostChangesAsync_AMissingSuccessorInAnyMatchingParentDomain_RejectsTheWholeAuxiliarySave(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, ownScope: false, includeAuxiliary: true),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await SeedAsync(context, cancellationToken);
        await SeedOtherGraphAsync(context, 11L, cancellationToken);
        await using var host =
            await context.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var owner = await context
            .Set<AuxiliaryInstance>()
            .SingleAsync(value => value.Id == 7, cancellationToken);

        owner.Version = "first-domain-host-successor";
        var child = await context
            .Set<AuxiliaryWindow>()
            .SingleAsync(cancellationToken);

        child.Start = new DateTime(
            2026,
            1,
            2,
            0,
            0,
            0,
            DateTimeKind.Utc);

        // Act
        var failure = await Record.ExceptionAsync(() =>
            context.SaveGraphHostChangesAsync(context.SaveChangesAsync, cancellationToken));

        var actual = await context
            .Set<AuxiliaryWindow>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        var stamps = await context
            .Set<AuxiliaryInstance>()
            .AsNoTracking()
            .ToArrayAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.Equal(
            GraphRollbackDisposition.ScopeRolledBackHostUsable,
            GraphFailures.Inspect(failure)
                ?.Disposition);

        Assert.Equal(new DateTime(2026, 1, 1), actual.Start);
        Assert.Equal(
            "initial-owned-by-host",
            stamps.Single(value => value.Id == 7)
                .Version);

        Assert.Equal(
            "other-initial-owned-by-host",
            stamps.Single(value => value.Id == 8)
                .Version);

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    private static void Configure(
        ModelBuilder model,
        bool ownScope,
        bool includeAuxiliary
    )
    {
        model
            .HasCharSet("utf8mb4")
            .UseCollation("utf8mb4_unicode_ci");

        Map<AuxiliaryInstance>("AuxProofInstances");
        model
            .Entity<AuxiliaryInstance>()
            .Property(row => row.Version)
            .HasMaxLength(80);

        Map<AuxiliaryNode>("AuxProofNodes");

        // WHY: Logical owner keys may repeat across graphs. A distinct PK makes the native
        // zero/multiple-domain cases genuine instead of relying on accidental global uniqueness.
        Map<AuxiliaryEdge>("AuxProofEdges");
        Map<AuxiliaryWindow>("AuxProofWindows");
        Map<AuxiliaryRecurrence>("AuxProofRecurrences");
        Map<AuxiliaryDuration>("AuxProofDurations");

        model.HasGraph<AuxiliaryGraph>(graph =>
        {
            graph
                .IsDirected()
                .IsMultigraph();

            graph.Instances<AuxiliaryInstance>(source => source
                .HasGraphKey(row => row.Id)
                .HasVersion(row => row.Version)
                .HasIncarnation(row => row.Incarnation));

            graph.Nodes<AuxiliaryNode>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.Edges<AuxiliaryEdge>(source =>
            {
                source
                    .HasGraphKey(row => row.GraphId)
                    .HasEdgeKey(row => row.LogicalId)
                    .HasSource(row => row.From)
                    .HasTarget(row => row.To);

                source.Validity(validity =>
                {
                    validity
                        .MultipleIntervals()
                        .Intervals<AuxiliaryWindow>(window =>
                        {
                            if (ownScope)
                            {
                                window.HasGraphKey(row => row.GraphId);
                            }

                            window
                                .HasEdgeKey(row => row.EdgeId)
                                .HasWindow(row => row.Start, row => row.End);
                        });

                    validity.Recurring<AuxiliaryRecurrence>(recurrence =>
                    {
                        if (ownScope)
                        {
                            recurrence.HasGraphKey(row => row.GraphId);
                        }

                        recurrence
                            .HasEdgeKey(row => row.EdgeId)
                            .HasRuleKey(row => row.Id)
                            .OnClearDeleteRow()
                            .Read(row => new GraphRecurrence.UtcPeriodic(
                                new GraphTimeWindow(row.Start, row.End),
                                TimeSpan.FromTicks(row.PeriodTicks),
                                default));
                    });
                });

                source.Durations(
                    new GraphDurations("aux-profile"),
                    durations =>
                        durations.Segments<AuxiliaryDuration>(section =>
                        {
                            if (ownScope)
                            {
                                section.HasGraphKey(row => row.GraphId);
                            }

                            section
                                .HasEdgeKey(row => row.EdgeId)
                                .HasWindow(row => row.Start, row => row.End)
                                .HasKind(row => row.Kind)
                                .HasBaseDuration(row => row.Duration);
                        }));
            });

            graph.HasHostReadProof<long>(
                "aux-proof",
                proof =>
                {
                    proof
                        .FromInstance<AuxiliaryInstance>()
                        .Nodes<AuxiliaryNode>()
                        .Edges<AuxiliaryEdge>();

                    if (includeAuxiliary)
                    {
                        proof
                            .Windows<AuxiliaryWindow>()
                            .Windows<AuxiliaryWindow>()
                            .Recurrences<AuxiliaryRecurrence>()
                            .DurationSections<AuxiliaryDuration>();
                    }
                });
        });

        return;

        void Map<TEntity>(
            string table
        )
            where TEntity : class
        {
            model
                .Entity<TEntity>()
                .ToTable(table)
                .UseStorageEngine("InnoDB")
                .HasKey("Id");

            model
                .Entity<TEntity>()
                .Property<long>("Id")
                .ValueGeneratedNever();
        }
    }

    private static async Task SeedAsync(
        NativeContext context,
        CancellationToken cancellationToken
    )
    {
        await context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO `AuxProofInstances` (`Id`,`Version`,`Incarnation`)
            VALUES (7,'initial-owned-by-host',1001)
            """,
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            "INSERT INTO `AuxProofNodes` (`Id`,`GraphId`) VALUES (1,7),(2,7)",
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            """INSERT INTO `AuxProofEdges` (`Id`,`LogicalId`,`GraphId`,`From`,`To`) VALUES (11,11,7,1,2)""",
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO `AuxProofWindows` (`Id`,`GraphId`,`EdgeId`,`Start`,`End`)
            VALUES (101,7,11,'2026-01-01','2026-01-03')
            """,
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO `AuxProofRecurrences` (`Id`,`GraphId`,`EdgeId`,`Start`,`End`,`PeriodTicks`)
            VALUES (201,7,11,'2026-01-01','2026-01-03',864000000000)
            """,
            cancellationToken);

        // WHY: The recurrence has no count or end bound, so its independent duration must cover every departure.
        await context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO `AuxProofDurations` (`Id`,`GraphId`,`EdgeId`,`Start`,`End`,`Kind`,`Duration`)
            VALUES (301,7,11,NULL,NULL,0,'00:01:00')
            """,
            cancellationToken);
    }

    private static async Task SeedOtherGraphAsync(
        NativeContext context,
        long logicalId,
        CancellationToken cancellationToken
    )
    {
        await context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO `AuxProofInstances` (`Id`,`Version`,`Incarnation`)
            VALUES (8,'other-initial-owned-by-host',2001)
            """,
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            "INSERT INTO `AuxProofNodes` (`Id`,`GraphId`) VALUES (3,8),(4,8)",
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            """INSERT INTO `AuxProofEdges` (`Id`,`LogicalId`,`GraphId`,`From`,`To`) VALUES (22,{0},8,3,4)""",
            new object[] { logicalId },
            cancellationToken);

        // WHY: A moved window must retain complete duration coverage in its actual target owner's independent data.
        await context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO `AuxProofDurations` (`Id`,`GraphId`,`EdgeId`,`Start`,`End`,`Kind`,`Duration`)
            VALUES (302,8,{0},NULL,NULL,0,'00:01:00')
            """,
            new object[] { logicalId },
            cancellationToken);
    }

    /// <summary>Retains explicit graph, node and multigraph edge identities.</summary>
    public sealed class AuxiliaryGraph : GraphAccess<long, long, long>;

    /// <summary>Owns the application's opaque version and nonreusing incarnation.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class AuxiliaryInstance
    {
        /// <summary>Gets or sets its canonical graph identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets its application-managed opaque successor.</summary>
        public string Version { get; set; } = string.Empty;

        /// <summary>Gets or sets its lifetime token.</summary>
        public long Incarnation { get; set; }
    }

    /// <summary>Supplies structural endpoints in the actual graph scope.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class AuxiliaryNode
    {
        /// <summary>Gets or sets its node identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets its mapped graph coordinate.</summary>
        public long GraphId { get; set; }
    }

    /// <summary>Supplies the complete independent owning edge identity.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class AuxiliaryEdge
    {
        /// <summary>Gets or sets its complete physical storage identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets its graph-scoped logical edge identity, independently of the physical PK.</summary>
        public long LogicalId { get; set; }

        /// <summary>Gets or sets its mapped graph coordinate.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets its source endpoint.</summary>
        public long From { get; set; }

        /// <summary>Gets or sets its target endpoint.</summary>
        public long To { get; set; }
    }

    /// <summary>Stores one actual interval row owned by an edge.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class AuxiliaryWindow
    {
        /// <summary>Gets or sets its complete physical locator.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets its optionally selected graph coordinate.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets its actual canonical parent identity.</summary>
        public long EdgeId { get; set; }

        /// <summary>Gets or sets its inclusive UTC lower bound.</summary>
        public DateTime? Start { get; set; }

        /// <summary>Gets or sets its exclusive UTC upper bound.</summary>
        public DateTime? End { get; set; }
    }

    /// <summary>Stores finite mapped inputs of a structured recurrence.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class AuxiliaryRecurrence
    {
        /// <summary>Gets or sets its rule and physical identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets its optionally selected graph coordinate.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets its actual canonical parent identity.</summary>
        public long EdgeId { get; set; }

        /// <summary>Gets or sets its first window's inclusive UTC bound.</summary>
        public DateTime? Start { get; set; }

        /// <summary>Gets or sets its first window's exclusive UTC bound.</summary>
        public DateTime? End { get; set; }

        /// <summary>Gets or sets its exact positive recurrence period.</summary>
        public long PeriodTicks { get; set; }
    }

    /// <summary>Stores one typed constant duration section.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class AuxiliaryDuration
    {
        /// <summary>Gets or sets its complete physical locator.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets its optionally selected graph coordinate.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets its actual canonical parent identity.</summary>
        public long EdgeId { get; set; }

        /// <summary>Gets or sets its inclusive UTC departure bound.</summary>
        public DateTime? Start { get; set; }

        /// <summary>Gets or sets its exclusive UTC departure bound.</summary>
        public DateTime? End { get; set; }

        /// <summary>Gets or sets the declared section form.</summary>
        public GraphDurationSectionKind Kind { get; set; }

        /// <summary>Gets or sets its exact constant duration.</summary>
        public TimeSpan Duration { get; set; }
    }
}
