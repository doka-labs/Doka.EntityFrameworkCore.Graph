namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Exercises actual typed input evaluation and local native edge mutation contracts.</summary>
public sealed class GraphLocalEdgeMutationTests
{
    internal static readonly GraphData<OptionalValues> OptionalData = new("local.optional");
    private readonly GraphDatabaseFixture _fixture;

    public GraphLocalEdgeMutationTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Gets independent supplied-null/default/omitted cases on every selected native profile.</summary>
    public static TheoryData<string, int> InputCases
    {
        get
        {
            var data = new TheoryData<string, int>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                data.Add(targets[index].Alias, 0);
                data.Add(targets[index].Alias, 1);
                data.Add(targets[index].Alias, 2);
            }

            return data;
        }
    }

    /// <summary>Gets directed and undirected named originals, including self edges and explicit key zero.</summary>
    public static TheoryData<string, EdgeKind, bool> NamedCases
    {
        get
        {
            var data = new TheoryData<string, EdgeKind, bool>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                data.Add(targets[index].Alias, EdgeKind.Directed, false);
                data.Add(targets[index].Alias, EdgeKind.Directed, true);
                data.Add(targets[index].Alias, EdgeKind.Undirected, false);
                data.Add(targets[index].Alias, EdgeKind.Undirected, true);
            }

            return data;
        }
    }

    /// <summary>Gets actual server SQL defaults and computed destinations independently of typed data roles.</summary>
    public static TheoryData<string, bool, bool> ServerCreationCases
    {
        get
        {
            var cases = new TheoryData<string, bool, bool>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                cases.Add(targets[index].Alias, false, false);
                cases.Add(targets[index].Alias, false, true);
                cases.Add(targets[index].Alias, true, false);
                cases.Add(targets[index].Alias, true, true);
            }

            return cases;
        }
    }

    /// <summary>Gets native matching and conflicting explicit-null claims on every selected profile.</summary>
    public static TheoryData<string, bool> NullClaimCases
    {
        get
        {
            var cases = new TheoryData<string, bool>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                cases.Add(targets[index].Alias, false);
                cases.Add(targets[index].Alias, true);
            }

            return cases;
        }
    }

    /// <summary>Gets two independent selected-proof operation variants on every native profile.</summary>
    public static TheoryData<string, bool> ProofCases => GraphMutationRollbackTests.OriginalEffects;

    /// <summary>Gets unknown, outside-closure and protected canonical dependency-domain input variants.</summary>
    public static TheoryData<string, int> AffectedDomainCases => InputCases;

    /// <summary>Gets explicit native snapshot-isolation OFF and ON profiles on every selected server.</summary>
    public static TheoryData<string, bool> NativeSnapshotCases => GraphMutationRollbackTests.OriginalEffects;

    /// <summary>Retains omission separately from explicit null and zero without evaluating getters twice.</summary>
    [Theory]
    [MemberData(nameof(InputCases))]
    public async Task Read_TypedOptionalClaims_KeepPresenceAndEvaluateEachGetterOnce(
        string target,
        int mode
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken:
            cancellationToken);

        await using var host = database.CreateContext();
        var source = GraphBinding
            .Create(host, typeof(LocalGraph))
            .Descriptor
            .Sources
            .Single(candidate => candidate.Kind is GraphSourceKind.Edge);

        var payloadProperty = source.Metadata.FindProperty(nameof(NativeEdge.Payload))
            ?? throw new InvalidOperationException("The fixture payload property is absent.");

        var tenantProperty = source.Metadata.FindProperty(nameof(NativeEdge.TenantId))
            ?? throw new InvalidOperationException("The fixture tenant property is absent.");

        var values = new OptionalValues(mode);
        var input = new GraphMutationValues.Input<OptionalValues>(OptionalData, values);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 8 },
            cancellationToken);

        using var observation = database.Probe.Observe();

        // Act
        var claims = input.Read(source, execution);
        var hasPayload = claims.Values.TryGetValue(payloadProperty, out var payload);
        var hasTenant = claims.Values.TryGetValue(tenantProperty, out var tenant);
        var retained = execution.RetainedRecords;
        claims.Dispose();

        // Assert
        Assert.Equal(mode != 0, hasPayload);
        Assert.Equal(mode == 2, hasTenant);
        Assert.Equal(
            mode == 2
                ? "value"
                : null,
            payload);

        Assert.Equal(
            mode == 2
                ? 0L
                : null,
            tenant);

        Assert.Equal(1, values.PayloadReads);
        Assert.Equal(1, values.TenantReads);
        Assert.Equal(
            mode switch
            {
                0 => 1L,
                1 => 2L,
                _ => 3L,
            },
            retained);

        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Empty(database.Probe.Commands);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    /// <summary>Preserves an input getter's original failure and releases partial claim accounting.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task Read_TypedGetterFailure_KeepsItsIdentityAndReleasesPartialClaims(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken:
            cancellationToken);

        await using var host = database.CreateContext();
        var source = GraphBinding
            .Create(host, typeof(LocalGraph))
            .Descriptor
            .Sources
            .Single(candidate => candidate.Kind is GraphSourceKind.Edge);

        var original = new InvalidOperationException("Injected typed input getter failure.");
        var values = new OptionalValues(2) { Failure = original };
        var input = new GraphMutationValues.Input<OptionalValues>(OptionalData, values);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 8 },
            cancellationToken);

        using var observation = database.Probe.Observe();

        // Act
        var failure = Record.Exception(() => input.Read(source, execution));

        // Assert
        Assert.Same(original, failure);
        Assert.Equal(1, values.PayloadReads);
        Assert.Equal(0, values.TenantReads);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Empty(database.Probe.Commands);
    }

    /// <summary>Rejects explicit null on the actual nonnullable destination without a native effect.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task Read_ExplicitNull_DoesNotBecomeOmissionForARequiredDestination(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureRequired,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken:
            cancellationToken);

        await using var host = database.CreateContext();
        var source = GraphBinding
            .Create(host, typeof(LocalGraph))
            .Descriptor
            .Sources
            .Single(candidate => candidate.Kind is GraphSourceKind.Edge);

        var values = new OptionalValues(1);
        var input = new GraphMutationValues.Input<OptionalValues>(OptionalData, values);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 8 },
            cancellationToken);

        using var observation = database.Probe.Observe();

        // Act
        var failure = Record.Exception(() => input.Read(source, execution));

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.InvalidRequest,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.Equal(1, values.PayloadReads);
        Assert.Equal(0, values.TenantReads);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Empty(database.Probe.Commands);
    }

    /// <summary>Persists explicit null/default and omission through the real public native writer.</summary>
    [Theory]
    [MemberData(nameof(InputCases))]
    public async Task AddEdgeAsync_PublicTypedEnsure_PreservesOmissionNullAndDefaultValues(
        string target,
        int mode
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken:
            cancellationToken);

        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var values = new OptionalValues(mode);
        var writer = host
            .Graph<LocalGraph>()
            .InGraph(7L)
            .Mutations()
            .WithData(OptionalData);

        using var observation = database.Probe.Observe();

        // Act
        var receipt = await writer.AddEdgeAsync(new EdgeInput<long>(1L, 2L), values, cancellationToken);
        var stored = await host
            .Set<NativeEdge>()
            .AsNoTracking()
            .Select(row => new
            {
                row.StorageId,
                row.GraphId,
                row.FromId,
                row.ToId,
                row.TenantId,
                row.Enabled,
                row.Payload,
            })
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphAddOutcome.Added, receipt.Outcome);
        Assert.Equal(1L, receipt.Edge.Source);
        Assert.Equal(2L, receipt.Edge.Target);
        Assert.Equal(EdgeKind.Directed, receipt.Edge.Kind);
        Assert.True(stored.StorageId > 0L);
        Assert.Equal(7L, stored.GraphId);
        Assert.Equal(1L, stored.FromId);
        Assert.Equal(2L, stored.ToId);
        Assert.Equal(
            mode == 2
                ? 0L
                : 42L,
            stored.TenantId);

        Assert.True(stored.Enabled);
        Assert.Equal(
            mode switch
            {
                0 => "fallback",
                1 => null,
                _ => "value",
            },
            stored.Payload);

        Assert.Equal(1, values.PayloadReads);
        Assert.Equal(1, values.TenantReads);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Single(
            database.Probe.Commands,
            command => command.Sql
                .StartsWith("INSERT INTO `NativeEdges`", StringComparison.Ordinal));
    }

    /// <summary>Does not demand creation-only values when the requested original is already present.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AddEdgeAsync_PublicStructureOnlyEnsure_AcceptsExistingRequiredPayloadWithoutCreationInput(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureRequired,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken:
            cancellationToken);

        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        await SeedOriginalAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var pending = new NativeNode
        {
            GraphId = 7L,
            Id = 99L,
            Enabled = true,
        };

        host.Add(pending);
        var writer = host
            .Graph<LocalGraph>()
            .InGraph(7L)
            .Mutations();

        using var observation = database.Probe.Observe();

        // Act
        var receipt = await writer.AddEdgeAsync(1L, 2L, cancellationToken);
        var pendingCount = await host
            .Set<NativeNode>()
            .CountAsync(row => row.Id == 99L, cancellationToken);

        var payload = await host
            .Set<NativeEdge>()
            .Select(row => row.Payload)
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphAddOutcome.AlreadyPresent, receipt.Outcome);
        Assert.Equal("value", payload);
        Assert.Equal(0, pendingCount);
        Assert.Equal(
            EntityState.Added,
            host.Entry(pending)
                .State);

        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql
                .StartsWith("INSERT INTO", StringComparison.Ordinal));

        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    /// <summary>Rejects a genuinely missing required creation value before dispatching any original insert.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AddEdgeAsync_PublicNewRequiredPayloadWithoutNative_DefaultRequiresExplicitInput(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureRequired,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken:
            cancellationToken);

        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var writer = host
            .Graph<LocalGraph>()
            .InGraph(7L)
            .Mutations();

        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(() => writer.AddEdgeAsync(1L, 2L, cancellationToken));
        var count = await host
            .Set<NativeEdge>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.InvalidRequest,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.Equal(0, count);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql
                .StartsWith("INSERT INTO", StringComparison.Ordinal));
    }

    /// <summary>Uses utf8mb4_unicode_ci native equality for an explicitly claimed existing payload.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AddEdgeAsync_PublicExistingDataClaim_UsesNativeCaseInsensitiveEquality(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken:
            cancellationToken);

        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        await SeedOriginalAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var values = new OptionalValues(2, "VALUE");
        var writer = host
            .Graph<LocalGraph>()
            .InGraph(7L)
            .Mutations()
            .WithData(OptionalData);

        using var observation = database.Probe.Observe();

        // Act
        var receipt = await writer.AddEdgeAsync(new EdgeInput<long>(1L, 2L), values, cancellationToken);
        var payload = await host
            .Set<NativeEdge>()
            .Select(row => row.Payload)
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphAddOutcome.AlreadyPresent, receipt.Outcome);
        Assert.Equal("value", payload);
        Assert.Equal(1, values.PayloadReads);
        Assert.Equal(1, values.TenantReads);
        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql
                .StartsWith("INSERT INTO", StringComparison.Ordinal));
    }

    /// <summary>Reports a genuine supplied-data conflict without replacing the stored value.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AddEdgeAsync_PublicExistingData_ConflictPreservesTheActualOriginal(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken:
            cancellationToken);

        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        await SeedOriginalAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var writer = host
            .Graph<LocalGraph>()
            .InGraph(7L)
            .Mutations()
            .WithData(OptionalData);

        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(() => writer.AddEdgeAsync(
            new EdgeInput<long>(1L, 2L),
            new OptionalValues(2, "different"),
            cancellationToken));

        var payload = await host
            .Set<NativeEdge>()
            .Select(row => row.Payload)
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.DataConflict,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.Equal("value", payload);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql
                .StartsWith("INSERT INTO", StringComparison.Ordinal));
    }

    /// <summary>Uses native IS NULL for an explicit null claim without replacing or defaulting existing data.</summary>
    [Theory]
    [MemberData(nameof(NullClaimCases))]
    public async Task AddEdgeAsync_PublicExistingExplicitNullClaim_ObeysActualNativeNullSemantics(
        string target,
        bool matches
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken:
            cancellationToken);

        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        await SeedOriginalAsync(host, cancellationToken);

        if (matches)
        {
            await host.Database.ExecuteSqlRawAsync("UPDATE `NativeEdges` SET `Payload` = NULL", cancellationToken);
        }

        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var writer = host
            .Graph<LocalGraph>()
            .InGraph(7L)
            .Mutations()
            .WithData(OptionalData);

        GraphEdgeAddReceipt<long, long, SimpleEdgeKey<long>>? receipt = null;
        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async () => receipt = await writer.AddEdgeAsync(
            new EdgeInput<long>(1L, 2L),
            new OptionalValues(1),
            cancellationToken));

        var payload = await host
            .Set<NativeEdge>()
            .Select(row => row.Payload)
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(
            matches
                ? null
                : "value",
            payload);

        if (matches)
        {
            Assert.Null(failure);
            Assert.Equal(
                GraphAddOutcome.AlreadyPresent,
                Assert.IsType<GraphEdgeAddReceipt<long, long, SimpleEdgeKey<long>>>(receipt)
                    .Outcome);
        }
        else
        {
            Assert.Equal(
                GraphMutationRejectionReason.DataConflict,
                Assert.IsType<GraphMutationRejectedException>(failure)
                    .Reason);

            Assert.Null(receipt);
        }

        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql
                .StartsWith("INSERT INTO", StringComparison.Ordinal));

        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>Deletes the actual authoritative original and treats a later absence as an ordinary outcome.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task RemoveAsync_Public_RemoveDeletesOneActualOriginal(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken:
            cancellationToken);

        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        await SeedOriginalAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var edge = host
            .Graph<LocalGraph>()
            .InGraph(7L)
            .Mutations()
            .Edge(1L, 2L);

        using var observation = database.Probe.Observe();

        // Act
        var receipt = await edge.RemoveAsync(cancellationToken);
        var count = await host
            .Set<NativeEdge>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphRemoveOutcome.Removed, receipt.Outcome);
        Assert.Equal(new SimpleEdgeKey<long>(1L, 2L, EdgeKind.Directed), receipt.Key);
        Assert.Equal(0, count);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Single(
            database.Probe.Commands,
            command => command.Sql
                .StartsWith("DELETE FROM `NativeEdges`", StringComparison.Ordinal));
    }

    /// <summary>
    /// Returns ordinary structural absence after validating the existing graph and both node references.
    /// </summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task RemoveAsync_Public_RemoveReportsOrdinaryAbsenceWithValidRequiredReferences(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken:
            cancellationToken);

        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var edge = host
            .Graph<LocalGraph>()
            .InGraph(7L)
            .Mutations()
            .Edge(1L, 2L);

        using var observation = database.Probe.Observe();

        // Act
        var receipt = await edge.RemoveAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphRemoveOutcome.AlreadyAbsent, receipt.Outcome);
        Assert.Equal(new SimpleEdgeKey<long>(1L, 2L, EdgeKind.Directed), receipt.Key);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql
                .StartsWith("DELETE FROM", StringComparison.Ordinal));

        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    /// <summary>Checks required principals even when the addressed structural edge has no original.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task RemoveAsync_PublicAbsentSimpleEdge_DoesNotHideAMissingRequiredNode(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken:
            cancellationToken);

        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var edge = host
            .Graph<LocalGraph>()
            .InGraph(7L)
            .Mutations()
            .Edge(1L, 99L);

        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(() => edge.RemoveAsync(cancellationToken));
        var count = await host
            .Set<NativeEdge>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphReferenceRole.Node,
            Assert.IsType<GraphReferenceException>(failure)
                .Role);

        Assert.Equal(0, count);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql
                .StartsWith("DELETE FROM", StringComparison.Ordinal));
    }

    /// <summary>
    /// Preserves logical zero independently of the generated physical locator and stored orientation.
    /// </summary>
    [Theory]
    [MemberData(nameof(NamedCases))]
    public async Task AddNamedEdgeAsync_PublicNamed_AddPreservesExplicitZeroAndActualMixedStructure(
        string target,
        EdgeKind kind,
        bool self
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureNamed,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken:
            cancellationToken);

        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var writer = host
            .Graph<LocalNamedGraph>()
            .InGraph(7L)
            .Mutations();

        var targetKey = self
            ? 1L
            : 2L;

        // Act
        var receipt = await writer.AddNamedEdgeAsync(0L, new EdgeInput<long>(1L, targetKey, kind), cancellationToken);
        var stored = await host
            .Set<LocalOriginal>()
            .AsNoTracking()
            .Select(row => new
            {
                row.StorageId,
                row.LogicalId,
                row.GraphId,
                row.FromId,
                row.ToId,
                row.Kind,
            })
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphAddOutcome.Added, receipt.Outcome);
        Assert.Equal(0L, receipt.Edge.Key);
        Assert.Equal(1L, receipt.Edge.Source);
        Assert.Equal(targetKey, receipt.Edge.Target);
        Assert.Equal(kind, receipt.Edge.Kind);
        Assert.True(stored.StorageId > 0L);
        Assert.Equal(0L, stored.LogicalId);
        Assert.Equal(7L, stored.GraphId);
        Assert.Equal(1L, stored.FromId);
        Assert.Equal(targetKey, stored.ToId);
        Assert.Equal(kind, stored.Kind);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    /// <summary>
    /// Accepts the reverse of one existing undirected original while returning its actual orientation.
    /// </summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AddNamedEdgeAsync_PublicNamedUndirected_ReverseEnsurePreservesTheStoredOriginalOrientation(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureNamed,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken:
            cancellationToken);

        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        await host.Database.ExecuteSqlRawAsync(
            """INSERT INTO `LocalOriginals` (`LogicalId`,`GraphId`,`FromId`,`ToId`,`Kind`) VALUES (9,7,1,2,1)""",
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var writer = host
            .Graph<LocalNamedGraph>()
            .InGraph(7L)
            .Mutations();

        // Act
        var receipt = await writer.AddNamedEdgeAsync(
            9L,
            new EdgeInput<long>(2L, 1L, EdgeKind.Undirected),
            cancellationToken);

        var count = await host
            .Set<LocalOriginal>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphAddOutcome.AlreadyPresent, receipt.Outcome);
        Assert.Equal(9L, receipt.Edge.Key);
        Assert.Equal(1L, receipt.Edge.Source);
        Assert.Equal(2L, receipt.Edge.Target);
        Assert.Equal(EdgeKind.Undirected, receipt.Edge.Kind);
        Assert.Equal(1, count);
    }

    /// <summary>Rejects a differing claimed structure of the same named original without changing that row.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AddNamedEdgeAsync_PublicNamedConflictingStructure_ReportsIdentityConflict(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureNamed,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken:
            cancellationToken);

        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        await host.Database.ExecuteSqlRawAsync(
            """INSERT INTO `LocalOriginals` (`LogicalId`,`GraphId`,`FromId`,`ToId`,`Kind`) VALUES (9,7,1,3,0)""",
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var writer = host
            .Graph<LocalNamedGraph>()
            .InGraph(7L)
            .Mutations();

        // Act
        var failure = await Record.ExceptionAsync(() => writer.AddNamedEdgeAsync(
            9L,
            new EdgeInput<long>(1L, 2L, EdgeKind.Directed),
            cancellationToken));

        var targetKey = await host
            .Set<LocalOriginal>()
            .Select(row => row.ToId)
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.IdentityConflict,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.Equal(3L, targetKey);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>Does not turn a missing required graph population into an already-absent named edge.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task RemoveAsync_PublicNamedAbsence_StillRequiresTheActualGraphInstance(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureNamed,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken:
            cancellationToken);

        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var edge = host
            .Graph<LocalNamedGraph>()
            .InGraph(99L)
            .Mutations()
            .Edge(9L);

        // Act
        var failure = await Record.ExceptionAsync(() => edge.RemoveAsync(cancellationToken));
        var count = await host
            .Set<LocalOriginal>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphReferenceRole.Graph,
            Assert.IsType<GraphReferenceException>(failure)
                .Role);

        Assert.Equal(0, count);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>Removes one independently addressed relationship while keeping a parallel original intact.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task RemoveAsync_PublicNamed_RemoveKeepsOtherOriginalsBetweenTheSameEndpoints(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureNamed,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken:
            cancellationToken);

        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        await host.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO `LocalOriginals` (`LogicalId`,`GraphId`,`FromId`,`ToId`,`Kind`)
            VALUES (0,7,1,2,0),(1,7,1,2,0)
            """,
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var edge = host
            .Graph<LocalNamedGraph>()
            .InGraph(7L)
            .Mutations()
            .Edge(0L);

        // Act
        var receipt = await edge.RemoveAsync(cancellationToken);
        var remaining = await host
            .Set<LocalOriginal>()
            .Select(row => row.LogicalId)
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphRemoveOutcome.Removed, receipt.Outcome);
        Assert.Equal(0L, receipt.Key);
        Assert.Equal(1L, remaining);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>
    /// Consumes an actual SQL default or an unmapped computed destination without Host initialization.
    /// </summary>
    [Theory]
    [MemberData(nameof(ServerCreationCases))]
    public async Task AddEdgeAsync_PublicCreation_ConsumesActualSqlDefaultOrUnmappedComputedData(
        string target,
        bool computed,
        bool typed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        Action<ModelBuilder> configure = computed
            ? ConfigureComputed
            : ConfigureSqlDefault;

        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken:
            cancellationToken);

        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var writer = host
            .Graph<LocalGraph>()
            .InGraph(7L)
            .Mutations();

        var input = new OptionalValues(0);
        using var observation = database.Probe.Observe();

        // Act
        var receipt = typed
            ? await writer
                .WithData(OptionalData)
                .AddEdgeAsync(
                    new EdgeInput<long>(1L, 2L),
                    input,
                    cancellationToken)
            : await writer.AddEdgeAsync(1L, 2L, cancellationToken);

        var payload = await host
            .Set<NativeEdge>()
            .Select(row => row.Payload)
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphAddOutcome.Added, receipt.Outcome);
        Assert.Equal(
            computed
                ? "1:2"
                : "sql-fallback",
            payload);

        Assert.Equal(
            typed && !computed
                ? 1
                : 0,
            input.PayloadReads);

        Assert.Equal(
            typed
                ? 1
                : 0,
            input.TenantReads);

        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
        var insert = Assert.Single(
            database.Probe.Commands,
            command => command.Sql
                .StartsWith("INSERT INTO `NativeEdges`", StringComparison.Ordinal));

        Assert.DoesNotContain("`Payload`", insert.Sql, StringComparison.Ordinal);
    }

    /// <summary>Rejects a writable typed data declaration for a computed destination at model validation.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CreateDatabaseAsync_ComputedDestination_CannotBeDeclaredAsWritableTypedData(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            await using var database = await _fixture.CreateDatabaseAsync(
                target,
                ConfigureComputedDataAssignment,
                hostFilters: false,
                accessRuleFilter: false,
                cancellationToken: cancellationToken);
        });

        // Assert
        Assert.Equal(
            GraphMappingFailureReason.ProtectedWrite,
            Assert.IsType<GraphMappingException>(failure)
                .Reason);
    }

    /// <summary>Writes the actual principal foreign keys without substituting public Guid identities.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AddEdgeAsync_PublicReferenceEndpoint_AddUsesTheProtectedPhysicalPrincipals(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            NativeGraphDefinitions.ConfigureJoined,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var source = new NativeJoinedNode
        {
            GraphId = 7L,
            PublicId = Guid.NewGuid(),
        };

        var destination = new NativeJoinedNode
        {
            GraphId = 7L,
            PublicId = Guid.NewGuid(),
        };

        await using (var setup = database.CreateContext())
        {
            setup.Add(new NativeGraphInstance { Id = 7L });
            setup.AddRange(source, destination);
            await setup.SaveChangesAsync(cancellationToken);
        }

        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var writer = host
            .Graph<NativeJoinedGraph>()
            .InGraph(7L)
            .Mutations();

        using var observation = database.Probe.Observe();

        // Act
        var receipt = await writer.AddEdgeAsync(source.PublicId, destination.PublicId, cancellationToken);
        var stored = await host
            .Set<NativeJoinedEdge>()
            .AsNoTracking()
            .Select(row => new
            {
                row.StorageId,
                row.FromStorageId,
                row.ToStorageId,
            })
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphAddOutcome.Added, receipt.Outcome);
        Assert.Equal(source.PublicId, receipt.Edge.Source);
        Assert.Equal(destination.PublicId, receipt.Edge.Target);
        Assert.True(stored.StorageId > 0L);
        Assert.Equal(source.StorageId, stored.FromStorageId);
        Assert.Equal(destination.StorageId, stored.ToStorageId);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    /// <summary>Returns stored converted key representatives after native case and accent equality.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AddEdgeAsync_PublicConvertedEndpoint_AddReturnsNativeCanonicalRepresentatives(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            NativeGraphDefinitions.ConfigureConverted,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using (var setup = database.CreateContext())
        {
            setup.Add(new NativeGraphInstance { Id = 7L });
            setup.AddRange(
                new NativeConvertedNode
                {
                    GraphId = 7L,
                    Id = new NativeCode("Caf\u00e9"),
                },
                new NativeConvertedNode
                {
                    GraphId = 7L,
                    Id = new NativeCode("Fin"),
                });

            await setup.SaveChangesAsync(cancellationToken);
        }

        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var writer = host
            .Graph<NativeConvertedGraph>()
            .InGraph(7L)
            .Mutations();

        using var observation = database.Probe.Observe();

        // Act
        var receipt = await writer.AddEdgeAsync(new NativeCode("CAFE"), new NativeCode("FIN"), cancellationToken);
        var stored = await host
            .Set<NativeConvertedEdge>()
            .AsNoTracking()
            .Select(row => new
            {
                row.From,
                row.To,
            })
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphAddOutcome.Added, receipt.Outcome);
        Assert.Equal(new NativeCode("Caf\u00e9"), receipt.Edge.Source);
        Assert.Equal(new NativeCode("Fin"), receipt.Edge.Target);
        Assert.Equal(new NativeCode("Caf\u00e9"), stored.From);
        Assert.Equal(new NativeCode("Fin"), stored.To);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    /// <summary>Writes every graph and endpoint component through its actual mapped property.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AddEdgeAsync_PublicComposite_AddKeepsCompleteScopeAndEndpointComponents(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            NativeGraphDefinitions.ConfigureComposite,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using (var setup = database.CreateContext())
        {
            setup.Add(
                new NativeCompositeInstance
                {
                    Tenant = 1L,
                    Graph = 7L,
                });

            setup.AddRange(
                new NativeCompositeNode
                {
                    Tenant = 1L,
                    Graph = 7L,
                    Kind = 2,
                    Local = "a",
                },
                new NativeCompositeNode
                {
                    Tenant = 1L,
                    Graph = 7L,
                    Kind = 9,
                    Local = "b",
                });

            await setup.SaveChangesAsync(cancellationToken);
        }

        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var graphKey = new NativeScopeKey(1L, 7L);
        var from = new NativeNodeKey(2, "a");
        var to = new NativeNodeKey(9, "b");
        var writer = host
            .Graph<NativeCompositeGraph>()
            .InGraph(graphKey)
            .Mutations();

        using var observation = database.Probe.Observe();

        // Act
        var receipt = await writer.AddEdgeAsync(from, to, cancellationToken);
        var stored = await host
            .Set<NativeCompositeEdge>()
            .AsNoTracking()
            .Select(row => new
            {
                row.Tenant,
                row.Graph,
                row.FromKind,
                row.FromLocal,
                row.ToKind,
                row.ToLocal,
            })
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphAddOutcome.Added, receipt.Outcome);
        Assert.Equal(graphKey, receipt.Edge.Graph.Key);
        Assert.Equal(from, receipt.Edge.Source);
        Assert.Equal(to, receipt.Edge.Target);
        Assert.Equal(1L, stored.Tenant);
        Assert.Equal(7L, stored.Graph);
        Assert.Equal(2, stored.FromKind);
        Assert.Equal("a", stored.FromLocal);
        Assert.Equal(9, stored.ToKind);
        Assert.Equal("b", stored.ToLocal);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    /// <summary>
    /// Inserts the discriminator owned by the selected actual EF leaf without constructing Host rows.
    /// </summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AddNamedEdgeAsync_PublicTph_AddUsesTheSelectedActualLeafDiscriminator(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureTph,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken:
            cancellationToken);

        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var writer = host
            .Graph<LocalTphGraph>()
            .InGraph(7L)
            .Mutations();

        using var observation = database.Probe.Observe();

        // Act
        var receipt = await writer.AddNamedEdgeAsync(
            9L,
            new EdgeInput<long>(1L, 2L, EdgeKind.Directed),
            cancellationToken);

        var discriminator = await host
            .Set<LocalOriginal>()
            .Select(row => EF.Property<string>(row, "OriginalType"))
            .SingleAsync(cancellationToken);

        var selectedCount = await host
            .Set<LocalTphOriginal>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphAddOutcome.Added, receipt.Outcome);
        Assert.Equal(9L, receipt.Edge.Key);
        Assert.Equal("selected", discriminator);
        Assert.Equal(1, selectedCount);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    /// <summary>
    /// Uses actual nonlocal source protection and a Host-native producer for selected-proof mutations.
    /// </summary>
    [Theory]
    [MemberData(nameof(ProofCases))]
    public async Task ToString_PublicSelectedProofMutation_ConsumesActualRuleClosureAndNativeSuccessor(
        string target,
        bool remove
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureProof,
            accessRuleFilter: true,
            hostFilters: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await SeedProofAsync(host, advance: true, cancellationToken);

        if (remove)
        {
            await SeedOriginalAsync(host, cancellationToken);
        }

        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var before = await host
            .Set<LocalProofOwner>()
            .Select(row => row.Revision)
            .SingleAsync(cancellationToken);

        var writer = host
            .Graph<LocalProofGraph>()
            .InGraph(7L)
            .Mutations();

        using var observation = database.Probe.Observe();

        // Act
        var outcome = remove
            ? (await writer
                .Edge(1L, 2L)
                .RemoveAsync(cancellationToken)).Outcome.ToString()
            : (await writer.AddEdgeAsync(1L, 2L, cancellationToken)).Outcome.ToString();

        var after = await host
            .Set<LocalProofOwner>()
            .Select(row => row.Revision)
            .SingleAsync(cancellationToken);

        var lifetime = await host
            .Set<LocalProofOwner>()
            .Select(row => row.Incarnation)
            .SingleAsync(cancellationToken);

        var count = await host
            .Set<NativeEdge>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(
            remove
                ? nameof(GraphRemoveOutcome.Removed)
                : nameof(GraphAddOutcome.Added),
            outcome);

        Assert.NotEqual(before, after);
        Assert.Equal(1001L, lifetime);
        Assert.Equal(
            remove
                ? 0
                : 1,
            count);

        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    /// <summary>Verifies selected-proof no-ops without changing the native proof or dispatching original DML.</summary>
    [Theory]
    [MemberData(nameof(ProofCases))]
    public async Task ToString_PublicSelectedProofNoop_KeepsTheActualPredecessor(
        string target,
        bool present
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureProof,
            accessRuleFilter: true,
            hostFilters: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await SeedProofAsync(host, advance: true, cancellationToken);

        if (present)
        {
            await SeedOriginalAsync(host, cancellationToken);
        }

        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var before = await host
            .Set<LocalProofOwner>()
            .Select(row => row.Revision)
            .SingleAsync(cancellationToken);

        var writer = host
            .Graph<LocalProofGraph>()
            .InGraph(7L)
            .Mutations();

        using var observation = database.Probe.Observe();

        // Act
        var outcome = present
            ? (await writer.AddEdgeAsync(1L, 2L, cancellationToken)).Outcome.ToString()
            : (await writer
                .Edge(1L, 2L)
                .RemoveAsync(cancellationToken)).Outcome.ToString();

        var after = await host
            .Set<LocalProofOwner>()
            .Select(row => row.Revision)
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(
            present
                ? nameof(GraphAddOutcome.AlreadyPresent)
                : nameof(GraphRemoveOutcome.AlreadyAbsent),
            outcome);

        Assert.Equal(before, after);
        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql
                    .StartsWith("INSERT INTO `NativeEdges`", StringComparison.Ordinal)
                || command.Sql.StartsWith("DELETE FROM `NativeEdges`", StringComparison.Ordinal));

        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    /// <summary>
    /// Rejects a stale Rule baseline rather than treating old ordinary membership as current authority.
    /// </summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AddEdgeAsync_PublicSelectedProof_RejectsChangedOldRuleBaselineBeforeOriginalDml(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureProof,
            accessRuleFilter: true,
            hostFilters: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await SeedProofAsync(host, advance: true, cancellationToken);

        // WHY: OFF reaches Graph's baseline comparison; the separate ON case preserves the
        // native conflict that can abort the Host before that comparison is possible.
        await host.Database.OpenConnectionAsync(cancellationToken);
        await MySqlTestSessionFacts.ApplySnapshotProfileAsync(host, false, cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var baseline = await host
            .Set<LocalProofOwner>()
            .Select(row => row.Revision)
            .SingleAsync(cancellationToken);

        await using var writer = database.CreateContext();
        await writer.Database.ExecuteSqlRawAsync(
            "DELETE FROM `NativeAccessRules` WHERE `GraphId` = 7 AND `NodeId` = 2",
            cancellationToken);

        var graph = host
            .Graph<LocalProofGraph>()
            .InGraph(7L)
            .Mutations();

        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(() => graph.AddEdgeAsync(1L, 2L, cancellationToken));

        // Assert
        // WHY: The message must remain null-safe when the type predicate fails before Assert.True returns.
        // ReSharper disable once ConditionalAccessQualifierIsNonNullableAccordingToAPIContract
        Assert.True(failure is GraphMutationRejectedException, failure?.ToString());
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.Equal("state-1001", baseline);
        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql
                .StartsWith("INSERT INTO `NativeEdges`", StringComparison.Ordinal));
    }

    /// <summary>Preserves a genuine native snapshot conflict and reports its completed whole-Host abort.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AddEdgeAsync_PublicSelectedProof_PreservesActualNativeSnapshotConflictAndHostAbort(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureProof,
            accessRuleFilter: true,
            hostFilters: false,
            cancellationToken: cancellationToken);

        var capture = new NativeOwnerFailure();
        await using var host = database.CreateContext(interceptor: capture);
        await SeedProofAsync(host, advance: true, cancellationToken);
        var originalSentinel = await host
            .Set<NativeNode>()
            .Where(row => row.Id == 3L)
            .Select(row => row.Payload)
            .SingleAsync(cancellationToken);

        if (!database.Target.IsMariaDb)
        {
            await MySqlTestDeadlock.CreateRowsAsync(host, cancellationToken);
        }

        await host.Database.OpenConnectionAsync(cancellationToken);
        await MySqlTestSessionFacts.ApplySnapshotProfileAsync(host, true, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await host.Database.ExecuteSqlRawAsync(
            "UPDATE `NativeNodes` SET `Payload` = 'host-before' WHERE `GraphId` = 7 AND `Id` = 3",
            cancellationToken);

        var baseline = await host
            .Set<LocalProofOwner>()
            .Select(row => row.Revision)
            .SingleAsync(cancellationToken);

        await using var writer = database.CreateContext();
        await writer.Database.ExecuteSqlRawAsync(
            "DELETE FROM `NativeAccessRules` WHERE `GraphId` = 7 AND `NodeId` = 2",
            cancellationToken);

        var graph = host
            .Graph<LocalProofGraph>()
            .InGraph(7L)
            .Mutations();

        capture.Armed = true;
        using var observation = database.Probe.Observe();

        // Act
        var failure = database.Target.IsMariaDb
            ? await Record.ExceptionAsync(() => graph.AddEdgeAsync(1L, 2L, cancellationToken))
            : await MySqlTestDeadlock.AbortHostAsync(
                host,
                writer,
                "SELECT `Id` FROM `LocalProofOwners` WHERE `Id`=7 FOR UPDATE",
                async callbackCancellationToken => _ = await graph.AddEdgeAsync(1L, 2L, callbackCancellationToken),
                cancellationToken);

        var active = await MySqlTestSessionFacts.ReadTransactionActiveAsync(host, cancellationToken);
        var sentinel = await host
            .Set<NativeNode>()
            .Where(row => row.Id == 3L)
            .Select(row => row.Payload)
            .SingleAsync(cancellationToken);

        // Assert
        // WHY: The message must remain null-safe when the type predicate fails before Assert.True returns.
        // ReSharper disable once ConditionalAccessQualifierIsNonNullableAccordingToAPIContract
        Assert.True(failure is MySqlException, failure?.ToString());
        var native = Assert.IsType<MySqlException>(failure);
        Assert.Equal(
            database.Target.IsMariaDb
                ? 1020
                : 1213,
            native.Number);

        Assert.Equal(
            database.Target.IsMariaDb
                ? "HY000"
                : "40001",
            native.SqlState);

        Assert.Same(capture.Failure, native);
        Assert.Equal(1, capture.Failures);
        Assert.Contains("LocalProofOwners", capture.Sql, StringComparison.Ordinal);
        Assert.Contains("FOR UPDATE", capture.Sql, StringComparison.Ordinal);
        Assert.Equal(
            GraphRollbackDisposition.HostAlreadyRolledBack,
            Assert.IsType<GraphFailureInfo>(GraphFailures.Inspect(native))
                .Disposition);

        Assert.Equal("state-1001", baseline);
        Assert.False(active);
        Assert.Equal(originalSentinel, sentinel);
        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql
                .StartsWith("INSERT INTO `NativeEdges`", StringComparison.Ordinal));

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    /// <summary>Independently observes native changed-owner locking under explicit OFF and ON settings.</summary>
    [Theory]
    [MemberData(nameof(NativeSnapshotCases))]
    public async Task ExecuteReaderAsync_RawNativeChangedOwnerLock_ObeysTheExplicitSnapshotProfile(
        string target,
        bool snapshot
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureProof,
            accessRuleFilter: true,
            hostFilters: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await SeedProofAsync(host, advance: true, cancellationToken);
        var originalSentinel = await host
            .Set<NativeNode>()
            .Where(row => row.Id == 3L)
            .Select(row => row.Payload)
            .SingleAsync(cancellationToken);

        await host.Database.OpenConnectionAsync(cancellationToken);
        await MySqlTestSessionFacts.ApplySnapshotProfileAsync(host, snapshot, cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await host.Database.ExecuteSqlRawAsync(
            "UPDATE `NativeNodes` SET `Payload` = 'host-before' WHERE `GraphId` = 7 AND `Id` = 3",
            cancellationToken);

        var baseline = await host
            .Set<LocalProofOwner>()
            .Select(row => row.Revision)
            .SingleAsync(cancellationToken);

        await using var writer = database.CreateContext();
        await writer.Database.ExecuteSqlRawAsync(
            "DELETE FROM `NativeAccessRules` WHERE `GraphId` = 7 AND `NodeId` = 2",
            cancellationToken);

        await using var command = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = transaction.GetDbTransaction();
        command.CommandText = "SELECT `Id`,`Revision`,`Incarnation` FROM `LocalProofOwners` WHERE `Id` = 7 FOR UPDATE";
        var found = false;
        string? current = null;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            found = await reader.ReadAsync(cancellationToken);

            if (found)
            {
                current = reader.GetString(1);
            }
        });

        var active = await MySqlTestSessionFacts.ReadTransactionActiveAsync(host, cancellationToken);
        var sentinel = await host
            .Set<NativeNode>()
            .Where(row => row.Id == 3L)
            .Select(row => row.Payload)
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal("state-1001", baseline);

        if (snapshot && database.Target.IsMariaDb)
        {
            // WHY: The message must remain null-safe when the type predicate fails before Assert.True returns.
            // ReSharper disable once ConditionalAccessQualifierIsNonNullableAccordingToAPIContract
            Assert.True(failure is MySqlException, failure?.ToString());
            var native = Assert.IsType<MySqlException>(failure);
            Assert.Equal(1020, native.Number);
            Assert.Equal("HY000", native.SqlState);
            Assert.False(found);
            Assert.Null(current);
            Assert.False(active);
            Assert.Equal(originalSentinel, sentinel);
        }
        else
        {
            Assert.Null(failure);
            Assert.True(found);
            Assert.Equal("state-1002", current);
            Assert.True(active);
            Assert.Equal("host-before", sentinel);
        }
    }

    /// <summary>Rolls back a verified original insertion when its required native proof does not advance.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AddEdgeAsync_PublicSelectedProofWithoutActualNativeSuccessor_CannotPublishAReceipt(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureProof,
            accessRuleFilter: true,
            hostFilters: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await SeedProofAsync(host, advance: false, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var writer = host
            .Graph<LocalProofGraph>()
            .InGraph(7L)
            .Mutations();

        // Act
        var failure = await Record.ExceptionAsync(() => writer.AddEdgeAsync(1L, 2L, cancellationToken));
        var count = await host
            .Set<NativeEdge>()
            .CountAsync(cancellationToken);

        // Assert
        var rejected = Assert.IsType<GraphMutationRejectedException>(failure);
        Assert.Equal(GraphMutationRejectionReason.StateInvariantViolation, rejected.Reason);
        Assert.Equal(0, count);
        Assert.Equal(
            GraphRollbackDisposition.ScopeRolledBackHostUsable,
            Assert.IsType<GraphFailureInfo>(GraphFailures.Inspect(rejected))
                .Disposition);

        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>Requires an actual closed dependency domain before original DML, including omitted defaults.</summary>
    [Theory]
    [MemberData(nameof(AffectedDomainCases))]
    public async Task AddEdgeAsync_PublicSelectedProof_QualifiesKnownAndUnknownAffectedDomainsBeforeOriginalDml(
        string target,
        int mode
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureProofWithEdgeDependency,
            accessRuleFilter: true,
            hostFilters: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await SeedProofAsync(host, advance: true, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var writer = host
            .Graph<LocalProofGraph>()
            .InGraph(7L)
            .Mutations();

        var input = new OptionalValues(
            mode == 0
                ? 0
                : 2,
            suppliedTenant: mode == 2
                ? 7L
                : 0L);

        GraphEdgeAddReceipt<long, long, SimpleEdgeKey<long>>? receipt = null;
        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async () => receipt = await writer
            .WithData(OptionalData)
            .AddEdgeAsync(new EdgeInput<long>(1L, 2L), input, cancellationToken));

        var count = await host
            .Set<NativeEdge>()
            .CountAsync(cancellationToken);

        // Assert
        if (mode == 2)
        {
            Assert.Null(failure);
            Assert.Equal(
                GraphAddOutcome.Added,
                Assert.IsType<GraphEdgeAddReceipt<long, long, SimpleEdgeKey<long>>>(receipt)
                    .Outcome);

            Assert.Equal(1, count);
        }
        else
        {
            Assert.Equal(
                GraphQueryFailureReason.UnsupportedCombination,
                Assert.IsType<GraphQueryException>(failure)
                    .Reason);

            Assert.Null(receipt);
            Assert.Equal(0, count);
            Assert.DoesNotContain(
                database.Probe.Commands,
                command => command.Sql
                    .StartsWith("INSERT INTO `NativeEdges`", StringComparison.Ordinal));
        }

        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    internal static void Configure(
        ModelBuilder model
    ) => ConfigureSource(model, writablePayload: true);

    private static void ConfigureSource(
        ModelBuilder model,
        bool writablePayload
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);

        // WHY: A nonzero server default distinguishes omission from an explicitly supplied CLR zero.
        model
            .Entity<NativeEdge>()
            .Property(row => row.TenantId)
            .HasDefaultValue(42L);

        model
            .Entity<NativeEdge>()
            .Property(row => row.Enabled)
            .HasDefaultValue(true);

        model
            .Entity<NativeEdge>()
            .Property(row => row.Payload)
            .HasDefaultValue("fallback")
            .UseCollation("utf8mb4_unicode_ci");

        model.HasGraph<LocalGraph>(graph =>
        {
            graph
                .HasIdentity("local.original.writer")
                .IsDirected()
                .AllowSelfEdges();

            graph.Instances<NativeGraphInstance>(instance => instance.HasGraphKey(row => row.Id));
            graph.Nodes<NativeNode>(node => node
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.Edges<NativeEdge>(edge =>
            {
                edge
                    .HasGraphKey(row => row.GraphId)
                    .HasSource(row => row.FromId)
                    .HasTarget(row => row.ToId)
                    .HasData(
                        OptionalData,
                        data =>
                        {
                            if (writablePayload)
                            {
                                data.MapOptional(value => value.Payload, row => row.Payload);
                            }

                            data.MapOptional(value => value.Tenant, row => row.TenantId);
                        });
            });
        });
    }

    private static void ConfigureRequired(
        ModelBuilder model
    )
    {
        Configure(model);
        model
            .Entity<NativeEdge>()
            .Property(row => row.Payload)
            .IsRequired();

        model
            .Entity<NativeEdge>()
            .Property(row => row.Payload)
            .HasDefaultValue(null);
    }

    private static void ConfigureSqlDefault(
        ModelBuilder model
    )
    {
        Configure(model);
        model
            .Entity<NativeEdge>()
            .Property(row => row.Payload)
            .HasDefaultValue(null)
            .HasDefaultValueSql("'sql-fallback'");
    }

    private static void ConfigureComputed(
        ModelBuilder model
    )
    {
        // WHY: A computed output is not a writable input role. The typed variant still maps
        // its independent tenant input and must not evaluate an unmapped payload getter.
        ConfigureSource(model, writablePayload: false);
        model
            .Entity<NativeEdge>()
            .Property(row => row.Payload)
            .HasDefaultValue(null)
            .HasComputedColumnSql("CONCAT(`FromId`, ':', `ToId`)");
    }

    private static void ConfigureComputedDataAssignment(
        ModelBuilder model
    )
    {
        Configure(model);
        model
            .Entity<NativeEdge>()
            .Property(row => row.Payload)
            .HasDefaultValue(null)
            .HasComputedColumnSql("CONCAT(`FromId`, ':', `ToId`)");
    }

    private static void ConfigureNamed(
        ModelBuilder model
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        model
            .Entity<LocalOriginal>()
            .ToTable("LocalOriginals")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<LocalOriginal>()
            .Property(row => row.LogicalId)
            .ValueGeneratedNever();

        model.HasGraph<LocalNamedGraph>(graph =>
        {
            graph
                .HasIdentity("local.named.writer")
                .IsMixed()
                .IsMultigraph()
                .AllowSelfEdges();

            graph.Instances<NativeGraphInstance>(instance => instance.HasGraphKey(row => row.Id));
            graph.Nodes<NativeNode>(node => node
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.Edges<LocalOriginal>(edge => edge
                .HasGraphKey(row => row.GraphId)
                .HasEdgeKey(row => row.LogicalId)
                .HasSource(row => row.FromId)
                .HasTarget(row => row.ToId)
                .HasKind(row => row.Kind));
        });
    }

    private static void ConfigureTph(
        ModelBuilder model
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        model
            .Entity<LocalOriginal>()
            .ToTable("LocalTphOriginals")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<LocalOriginal>()
            .Property(row => row.LogicalId)
            .ValueGeneratedNever();

        model
            .Entity<LocalOriginal>()
            .HasDiscriminator<string>("OriginalType")
            .HasValue<LocalOriginal>("base")
            .HasValue<LocalTphOriginal>("selected");

        model.HasGraph<LocalTphGraph>(graph =>
        {
            graph
                .HasIdentity("local.tph.writer")
                .IsMixed()
                .IsMultigraph()
                .AllowSelfEdges();

            graph.Instances<NativeGraphInstance>(instance => instance.HasGraphKey(row => row.Id));
            graph.Nodes<NativeNode>(node => node
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.Edges<LocalTphOriginal>(edge => edge
                .HasGraphKey(row => row.GraphId)
                .HasEdgeKey(row => row.LogicalId)
                .HasSource(row => row.FromId)
                .HasTarget(row => row.ToId)
                .HasKind(row => row.Kind));
        });
    }

    internal static void ConfigureProof(
        ModelBuilder model
    ) => ConfigureProofSources(model, edgeDependency: false);

    private static void ConfigureProofWithEdgeDependency(
        ModelBuilder model
    ) => ConfigureProofSources(model, edgeDependency: true);

    private static void ConfigureProofSources(
        ModelBuilder model,
        bool edgeDependency
    )
    {
        Configure(model);
        model
            .Entity<LocalProofOwner>()
            .ToTable("LocalProofOwners")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<LocalProofOwner>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<LocalProofOwner>()
            .Property(row => row.Revision)
            .HasMaxLength(80)
            .UseCollation("utf8mb4_bin");

        model
            .Entity<NativeAccessRule>()
            .ToTable("NativeAccessRules")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.GraphId,
                row.NodeId,
                row.TenantId,
            });

        model
            .Entity<NativeAccessRule>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model.HasGraph<LocalProofGraph>(graph =>
        {
            graph
                .HasIdentity("local.protected.writer")
                .IsDirected()
                .AllowSelfEdges();

            graph.Instances<LocalProofOwner>(source => source
                .HasGraphKey(row => row.Id)
                .HasVersion(row => row.Revision)
                .HasIncarnation(row => row.Incarnation));

            graph.Nodes<NativeNode>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id)
                .WhereSource(row => row.Enabled));

            graph.Edges<NativeEdge>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasSource(row => row.FromId)
                .HasTarget(row => row.ToId)
                .HasData(
                    OptionalData,
                    data => data.MapOptional(value => value.Tenant, row => row.TenantId)));

            graph.HasHostReadProof<long>(
                "local-proof",
                proof =>
                {
                    proof
                        .FromInstance<LocalProofOwner>()
                        .Nodes<NativeNode>()
                        .Edges<NativeEdge>()
                        .Dependency<NativeAccessRule>(row => row.GraphId);

                    if (edgeDependency)
                    {
                        proof.Dependency<NativeEdge>(row => row.TenantId);
                    }
                });
        });
    }

    internal static async Task SeedProofAsync(
        NativeContext host,
        bool advance,
        CancellationToken cancellationToken
    )
    {
        await SeedAsync(host, cancellationToken);
        var maria = await GraphHostLifetimeFixture.CreateAsync(host, "LocalProofLifetimes", cancellationToken);
        var lifetime = await GraphHostLifetimeFixture.NextAsync(host, "LocalProofLifetimes", cancellationToken);

        await host.Database.ExecuteSqlRawAsync(
            """INSERT INTO `LocalProofOwners` (`Id`,`Revision`,`Incarnation`) VALUES (7,{0},{1})""",
            new object[] { "state-" + lifetime.ToString(CultureInfo.InvariantCulture), lifetime },
            cancellationToken);

        await host.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO `NativeAccessRules` (`Id`,`GraphId`,`NodeId`,`TenantId`)
            VALUES (1,7,1,0),(2,7,2,0),(3,7,3,0)
            """,
            cancellationToken);

        await GraphHostLifetimeFixture.ExecuteDdlAsync(
            host,
            $$"""
            CREATE TRIGGER `LocalProofRuleRemoved` AFTER DELETE ON `NativeAccessRules` FOR EACH ROW
            {{GraphHostLifetimeFixture.AdvanceOwnerSql(
                maria,
                "LocalProofLifetimes",
                "LocalProofOwners",
                "OLD.`GraphId`")}}
            """,
            cancellationToken);

        if (advance)
        {
            await GraphHostLifetimeFixture.ExecuteDdlAsync(
                host,
                $$"""
                CREATE TRIGGER `LocalProofEdgeAdded` AFTER INSERT ON `NativeEdges` FOR EACH ROW
                {{GraphHostLifetimeFixture.AdvanceOwnerSql(
                    maria,
                    "LocalProofLifetimes",
                    "LocalProofOwners",
                    "NEW.`GraphId`")}}
                """,
                cancellationToken);

            await GraphHostLifetimeFixture.ExecuteDdlAsync(
                host,
                $$"""
                CREATE TRIGGER `LocalProofEdgeRemoved` AFTER DELETE ON `NativeEdges` FOR EACH ROW
                {{GraphHostLifetimeFixture.AdvanceOwnerSql(
                    maria,
                    "LocalProofLifetimes",
                    "LocalProofOwners",
                    "OLD.`GraphId`")}}
                """,
                cancellationToken);
        }
    }

    internal static Task SeedAsync(
        NativeContext host,
        CancellationToken cancellationToken
    ) => host.Database.ExecuteSqlRawAsync(
        """
        INSERT INTO `NativeGraphs` (`Id`)
        VALUES (7);INSERT INTO `NativeNodes` (`GraphId`,`Id`,`TenantId`,`Enabled`)
        VALUES (7,1,0,1),(7,2,0,1),(7,3,0,1)
        """,
        cancellationToken);

    internal static Task SeedOriginalAsync(
        NativeContext host,
        CancellationToken cancellationToken
    ) => host.Database.ExecuteSqlRawAsync(
        """
        INSERT INTO `NativeEdges` (`GraphId`,`FromId`,`ToId`,`TenantId`,`Enabled`,`Payload`)
        VALUES (7,1,2,0,1,'value')
        """,
        cancellationToken);

    /// <summary>Captures the real failed native owner command without replacing or throwing its exception.</summary>
    private sealed class NativeOwnerFailure : DbCommandInterceptor
    {
        internal bool Armed { get; set; }
        internal Exception? Failure { get; private set; }
        internal int Failures { get; private set; }
        internal string Sql { get; private set; } = string.Empty;

        /// <inheritdoc />
        public override Task CommandFailedAsync(
            DbCommand command,
            CommandErrorEventData eventData,
            CancellationToken cancellationToken
        )
        {
            if (Armed
                && command.CommandText.Contains("LocalProofOwners", StringComparison.Ordinal)
                && command.CommandText.EndsWith(" FOR UPDATE", StringComparison.Ordinal))
            {
                Failures++;
                Failure ??= eventData.Exception;
                Sql = command.CommandText;
            }

            return Task.CompletedTask;
        }
    }

    /// <summary>Defines the real mapped graph used by the original writer controls.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class LocalGraph : GraphAccess<long, long> { }

    /// <summary>Declares independently named originals and explicit kinds within one mixed graph.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class LocalNamedGraph : GraphAccess<long, long, long> { }

    /// <summary>Declares one actual mapped TPH leaf as its original edge source.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class LocalTphGraph : GraphAccess<long, long, long> { }

    /// <summary>Maps one logical named relationship independently of its generated physical row locator.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public class LocalOriginal
    {
        /// <summary>Gets or sets the generated native row locator.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the independently supplied logical edge identity.</summary>
        public long LogicalId { get; set; }

        /// <summary>Gets or sets the complete graph population key.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the complete source node key.</summary>
        public long FromId { get; set; }

        /// <summary>Gets or sets the complete target node key.</summary>
        public long ToId { get; set; }

        /// <summary>Gets or sets the explicitly mapped original structural kind.</summary>
        public EdgeKind Kind { get; set; }
    }

    /// <summary>Selects the actual mapped leaf whose discriminator the native writer must preserve.</summary>
    public sealed class LocalTphOriginal : LocalOriginal { }

    /// <summary>Declares nonlocal Rule membership with a selected native Host proof.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class LocalProofGraph : GraphAccess<long, long> { }

    /// <summary>Owns an opaque Host revision and a native nonreusing lifetime for the protected fixture.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class LocalProofOwner : INativeHostEntity
    {
        /// <summary>Records unexpected entity construction during observed Graph operations.</summary>
        public LocalProofOwner()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the complete graph population identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the Host-native opaque revision.</summary>
        public string Revision { get; set; } = string.Empty;

        /// <summary>Gets or sets the native nonreusing lifetime.</summary>
        public long Incarnation { get; set; }
    }

    /// <summary>Records each actual typed getter invocation without capturing mutable values in the mapping.</summary>
    public sealed class OptionalValues
    {
        private readonly int _mode;
        private readonly string _supplied;
        private readonly long _suppliedTenant;

        public OptionalValues(
            int mode,
            string supplied = "value",
            long suppliedTenant = 0L
        )
        {
            _mode = mode;
            _supplied = supplied;
            _suppliedTenant = suppliedTenant;
        }

        /// <summary>Gets the number of payload evaluations in this request.</summary>
        public int PayloadReads { get; private set; }

        /// <summary>Gets the number of tenant evaluations in this request.</summary>
        public int TenantReads { get; private set; }

        /// <summary>Gets an optional independent Host getter failure used by the negative control.</summary>
        public Exception? Failure { get; init; }

        /// <summary>Gets omitted, explicitly null or explicitly supplied payload data.</summary>
        public GraphValue<string?> Payload
        {
            get
            {
                PayloadReads++;

                if (Failure is { } failure)
                {
                    throw failure;
                }

                return _mode switch
                {
                    0 => GraphValue.Omitted<string?>(),
                    1 => GraphValue.Specified<string?>(null),
                    _ => GraphValue.Specified<string?>(_supplied),
                };
            }
        }

        /// <summary>Gets an omitted or explicitly supplied tenant value, including zero.</summary>
        public GraphValue<long> Tenant
        {
            get
            {
                TenantReads++;

                return _mode == 2
                    ? GraphValue.Specified(_suppliedTenant)
                    : GraphValue.Omitted<long>();
            }
        }
    }
}
