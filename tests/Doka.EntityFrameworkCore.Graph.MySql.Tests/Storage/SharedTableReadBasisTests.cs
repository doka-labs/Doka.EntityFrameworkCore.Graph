namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Qualifies read admission separately from shared-row mutation permission.</summary>
public sealed class SharedTableReadBasisTests
{
    // WHY: The static model callback that reads this probe is shared by every test in the process and receives no test
    // context; AsyncLocal scopes the probe to the current test's asynchronous flow.
    private static readonly AsyncLocal<Exception?> s_conversionFailure = new();

    // WHY: The static model callback that reads this probe is shared by every test in the process and receives no test
    // context; AsyncLocal scopes the probe to the current test's asynchronous flow.
    private static readonly AsyncLocal<PayloadCounter?> s_payloadReads = new();
    private readonly GraphDatabaseFixture _servers;

    /// <summary>Initializes the service with the borrowed Host context.</summary>
    /// <param name="servers">Owns isolated native databases for the selected profiles.</param>
    public SharedTableReadBasisTests(
        GraphDatabaseFixture servers
    )
    {
        _servers = servers;
    }

    /// <summary>Exercises actual principal and dependent roots under both acquisition paths.</summary>
    public static TheoryData<string, bool, bool, bool> Shapes
    {
        get
        {
            var result = new TheoryData<string, bool, bool, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var required in new[] { false, true })
                {
                    foreach (var principal in new[] { false, true })
                    {
                        foreach (var configured in new[] { false, true })
                        {
                            result.Add(target.Alias, required, principal, configured);
                        }
                    }
                }
            }

            return result;
        }
    }

    /// <summary>Executes the same configured public maintenance control for both shared populations.</summary>
    public static TheoryData<string, bool> Populations
    {
        get
        {
            var result = new TheoryData<string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                result.Add(target.Alias, false);
                result.Add(target.Alias, true);
            }

            return result;
        }
    }

    /// <summary>Changes actual native identity or an otherwise implicit presence input.</summary>
    public static TheoryData<string, string> DriftCases => Cases(
        "primary",
        "primary-prefix",
        "presence-width",
        "presence-sign",
        "presence-null",
        "presence-missing",
        "text-collation");

    /// <summary>Interrupts each independently owned source read stage.</summary>
    public static TheoryData<string, string> Failures => Cases("dispatch", "dispose", "converter", "cancel");

    /// <summary>Locks excluded physical rows and a genuinely empty native range.</summary>
    public static TheoryData<string, string> Ranges => Cases("global-hidden", "source-hidden", "presence", "empty");

    /// <summary>Exercises complete dependency coverage and stale ordinary/current predecessors.</summary>
    public static TheoryData<string, string> DependencyCases => Cases("complete", "missing-union", "stale");

    /// <summary>Uses complete native addresses, a collation alias and a foreign graph counter.</summary>
    public static TheoryData<string, string> PointCases => Cases("native-ci", "foreign-graph", "partial");

    /// <summary>
    /// Exercises runtime/generated compact maps for both shared-row populations and native decoys.
    /// </summary>
    public static TheoryData<string, bool, bool, string> CompactOriginalCases
    {
        get
        {
            var cases = new TheoryData<string, bool, bool, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var required in new[] { false, true })
                {
                    foreach (var generated in new[] { false, true })
                    {
                        // WHY: Healthy aliases and damaged native witnesses are independent validation inputs.
                        cases.Add(target.Alias, required, generated, "ordinary");
                        cases.Add(target.Alias, required, generated, "decoded-alias");
                        cases.Add(target.Alias, required, generated, "corrupt-witness");
                    }
                }
            }

            return cases;
        }
    }

    private static async ValueTask DropPartitionReferencesAsync(
        DbContext context,
        CancellationToken cancellationToken
    )
    {
        List<(string Table, string Constraint)> references = [];

        await using (var command = context
            .Database
            .GetDbConnection()
            .CreateCommand())
        {
            command.CommandText = """
            SELECT DISTINCT TABLE_NAME, CONSTRAINT_NAME
            FROM information_schema.KEY_COLUMN_USAGE
            WHERE REFERENCED_TABLE_SCHEMA = DATABASE() AND REFERENCED_TABLE_NAME = 'SharedRows' AND
            REFERENCED_COLUMN_NAME = 'Partition'
            """;

            await using var reader = await command.ExecuteReaderAsync(cancellationToken);

            while (await reader.ReadAsync(cancellationToken))
            {
                references.Add((reader.GetString(0), reader.GetString(1)));
            }
        }

        // WHY: Drop the previously captured foreign keys in their recorded fixture order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var referenceIndex = 0; referenceIndex < references.Count; referenceIndex++)
        {
            var reference = references[referenceIndex];
            var table = $$"""`{{reference.Table.Replace("`", "``", StringComparison.Ordinal)}}`""";
            var constraint = $$"""`{{reference.Constraint.Replace("`", "``", StringComparison.Ordinal)}}`""";
            await using var command = context
                .Database
                .GetDbConnection()
                .CreateCommand();

            command.CommandText = $$"""ALTER TABLE {{table}} DROP FOREIGN KEY {{constraint}}""";
            command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
    }

    private static async ValueTask CompleteGuardAsync(
        MySqlGraphMutationScope frame,
        MySqlGraphNativeProofGuard? guard,
        CancellationToken cancellationToken
    )
    {
        if (guard is not null)
        {
            guard.SealSourceBefore();
            await guard.VerifyUnchangedAsync(cancellationToken);
        }

        await frame.CompleteAsync(cancellationToken);
        guard?.Complete(frame);
        guard?.Dispose();
    }

    private static TheoryData<string, string> Cases(
        params string[] names
    )
    {
        var result = new TheoryData<string, string>();

        var selectedTargets = MariaDbTarget.Selected();

        // WHY: Preserve catalog order when generating each selected native target's test cases.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
        {
            var target = selectedTargets[targetIndex];
            foreach (var name in names)
            {
                result.Add(target.Alias, name);
            }
        }

        return result;
    }

    /// <summary>Genuine protected pages retain complete native PK positions and exact EF admission.</summary>
    [Theory]
    [MemberData(nameof(Shapes))]
    public async Task InspectAsync_SharedSources_MatchOrdinaryEfAcrossNativePages(
        string target,
        bool required,
        bool principal,
        bool configured
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, required, principal, configured, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        using var counter = new PayloadCounter();
        var expected = principal
            ? await context
                .Set<Principal>()
                .Where(row => row.GraphId == 7 && row.Enabled)
                .OrderBy(row => row.Id)
                .Select(row => new object?[]
                {
                    row.Id, row.Storage, row.Payload, EF.Property<int?>(row, "payload"),
                })
                .ToListAsync(cancellationToken)
            : await context
                .Set<Detail>()
                .Where(row => row.GraphId == 7 && row.Enabled)
                .OrderBy(row => row.Id)
                .Select(row => new object?[]
                {
                    row.Id, row.Storage, row.Payload, EF.Property<int?>(row, "payload"),
                })
                .ToListAsync(cancellationToken);

        var expectedCalls = counter.Calls;
        counter.Calls = 0;
        var binding = GraphBinding.Create(context, typeof(SharedGraph));
        var source = binding.Descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Edge);
        var execution =
            new GraphExecutionScope(new GraphQueryOptions { MaxRetainedSearchStates = 4096 }, cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame =
            await MySqlGraphMutationScope.OpenAsync(binding, execution, boundary, cancellationToken);

        using var guard = configured
            ? new MySqlGraphNativeProofGuard(frame)
            : null;

        if (guard is not null)
        {
            var proof = Assert.Single(binding.Descriptor.HostReadProofs);
            await guard.ProtectAsync(
                [new MySqlGraphHostDomainProtection.DomainRequest(binding, proof, GraphInstanceKey.Of(7L), [])],
                cancellationToken);
        }

        List<object?[]> actual = [];
        var properties = new[]
        {
            source.Metadata.FindProperty(nameof(Detail.Id))!,
            source.Metadata.FindProperty(nameof(Detail.Storage))!,
            source.Metadata.FindProperty(nameof(Detail.Payload))!,
            source.Metadata.FindProperty("payload")!,
        };

        using var observation = database.Probe.Observe();

        // Act
        using (var scope =
            await MySqlGraphWriteProtection.InspectAsync(frame, binding, 7L, [source], guard, cancellationToken))
        {
            using var current = scope.OpenSource(source, properties);
            var ended = false;

            for (var turn = 0; turn < 8; turn++)
            {
                using var page = await current.ReadAsync(1, cancellationToken);

                if (page is null)
                {
                    ended = true;

                    break;
                }

                Assert.Equal(1, page.Count);
                actual.Add(
                    properties
                        .Select(property => page.Root.Value(page[0], property))

                        // WHY: Keep this eager materialization explicit instead of using a spread.
                        // ReSharper disable once UseCollectionExpression
                        .ToArray());
            }

            Assert.True(ended);
            await scope.ValidateCapturedProofsAsync(cancellationToken);
        }

        await CompleteGuardAsync(frame, guard, cancellationToken);

        // Assert
        Assert.Equal(
            principal && !required
                ? new long[] { 11, 12, 13, 94 }
                : [11L, 12L, 13L],
            expected.Select(row => (long)row[0]!));

        Assert.Equal(expected.Count, actual.Count);
        Assert.Equal(expectedCalls, counter.Calls);
        actual = actual
            .OrderBy(row => (long)row[0]!)

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToList();

        for (var index = 0; index < actual.Count; index++)
        {
            Assert.Equal(expected[index], actual[index]);
            Assert.Equal(100L, actual[index][1]);
        }

        Assert.Throws<GraphQueryException>(() => MySqlGraphWriterSourceQuery.ValidatePhysicalShape(source.Metadata));
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    /// <summary>Public maintenance acquires the declared B/P union before opening shared source reads.</summary>
    [Theory]
    [MemberData(nameof(Populations))]
    public async Task InGraph_ConfiguredPublicMaintenance_ReadsTheSameSharedDefinition(
        string target,
        bool required
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, required, false, true, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        using var observation = database.Probe.Observe();

        // Act
        var graph = context
            .Graph<SharedGraph>()
            .InGraph(7L);

        var plan = await graph.PlanRebuildAsync(cancellationToken);
        await graph.RebuildAsync(cancellationToken);
        var report = await graph.ValidateAsync(cancellationToken);
        var edge = graph
            .Mutations()
            .Edge(11L);

        var mutationSupport = edge.InspectSupport(GraphEdgeMutationOperation.Remove);
        var mutation = await Record.ExceptionAsync(() => edge.RemoveAsync(cancellationToken));
        var principalRows = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `SharedRows` WHERE `Partition`='ALPHA' AND `Storage`=101",
            cancellationToken);

        // Assert
        Assert.Equal(GraphRebuildReadiness.Ready, plan.Readiness);
        Assert.True(report.IsValid);
        Assert.Equal(GraphSupportStatus.Unsupported, mutationSupport.Status);
        Assert.NotNull(mutation);
        Assert.Equal(1L, principalRows);
        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql.StartsWith(
                "DELETE FROM `SharedRows`",
                StringComparison.OrdinalIgnoreCase));

        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    /// <summary>
    /// A valid FK to another physical row cannot replace the participating original's native witness.
    /// </summary>
    [Theory]
    [MemberData(nameof(Populations))]
    public async Task RebuildAsync_DerivedOwner_DistinguishesNative101And102WithTheSameDecodedLocator(
        string target,
        bool required
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, required, false, true, cancellationToken);
        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            context,
            "UPDATE `SharedRows` SET `Id`=11,`Enabled`=0 WHERE `Partition`='ALPHA' AND `Storage`=102",
            cancellationToken);

        var decoded = await context
            .Set<Detail>()
            .Where(row => row.GraphId == 7
                && row.Id == 11
                && row.Partition == "ALPHA")
            .OrderBy(row => row.Storage)
            .Select(row => row.Storage)
            .ToArrayAsync(cancellationToken);

        var binding = GraphBinding.Create(context, typeof(SharedGraph));
        var source = binding.Descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Edge);
        var adjacency = binding.Descriptor.Adjacency!;
        var original = adjacency.Originals.Single(candidate => candidate.SourcePaths.Contains(source.Path));
        var storage = original
            .ScopedPrincipalTuple
            .Select((property, index) => (property, index))
            .Single(item => item.property.Name == nameof(Detail.Storage))
            .index;

        var ownerRole = adjacency.Tables.Single(table => table.Role is GraphAdjacencyTableRole.MultiOwner);
        var ownerType = context.Model.FindEntityType(ownerRole.EntityName)!;
        var owner = new MySqlGraphMutationTable(
            ownerType,
            context.GetService<ISqlGenerationHelper>());

        var physical = owner.Column(original.WitnessTuple[storage].Metadata);
        var identity = $$"""{{owner.Column(owner.Property("S0"))}}=7 AND {{owner.Column(owner.Property("L0"))}}=11""";
        var graph = context
            .Graph<SharedGraph>()
            .InGraph(7L);

        // Act
        await graph.RebuildAsync(cancellationToken);
        var correct = await graph.ValidateAsync(cancellationToken);
        var before = await MaintenanceFixture.ScalarAsync(
            context,
            $$"""SELECT {{physical}} FROM {{owner.Address}} WHERE {{identity}}""",
            cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            context,
            $$"""UPDATE {{owner.Address}} SET {{physical}}=102 WHERE {{identity}}""",
            cancellationToken);

        var after = await MaintenanceFixture.ScalarAsync(
            context,
            $$"""SELECT {{physical}} FROM {{owner.Address}} WHERE {{identity}}""",
            cancellationToken);

        var foreignKeys =
            await MaintenanceFixture.ScalarAsync(context, "SELECT @@FOREIGN_KEY_CHECKS", cancellationToken);

        await using var verification = await context.Database.BeginTransactionAsync(cancellationToken);
        var corrupted = await graph.ValidateAsync(cancellationToken);

        // Assert
        Assert.Equal([100L, 100L], decoded);
        Assert.True(correct.IsValid);
        Assert.Equal(101L, before);
        Assert.Equal(102L, after);
        Assert.Equal(1L, foreignKeys);
        Assert.False(corrupted.IsValid);
        Assert.Contains(corrupted.Findings, finding => finding.Code is GraphValidationCode.DerivedState);
        Assert.Same(verification, context.Database.CurrentTransaction);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Validates each independently selected healthy or corrupted compact native witness.</summary>
    /// <param name="target">The selected native server.</param>
    /// <param name="required">Whether the shared-row navigation is required.</param>
    /// <param name="generated">Whether the query uses a generated model.</param>
    /// <param name="variant">The ordinary, healthy decoded-alias, or corrupted native-witness fixture.</param>
    [Theory]
    [MemberData(nameof(CompactOriginalCases))]
    public async Task ValidateAsync_CompactOriginalMaps_PreserveNativeIdentityAndCurrentWitness(
        string target,
        bool required,
        bool generated,
        string variant
    )
    {
        // Arrange
        var corruptSource = variant is "decoded-alias" or "corrupt-witness";
        var corruptWitness = variant is "corrupt-witness";
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(
            target,
            required,
            false,
            true,
            cancellationToken,
            filters: !generated,
            compactOriginals: true);

        using var compiler = generated
            ? new GraphCompilerDriver()
            : null;

        IModel? compiledModel = null;

        if (generated)
        {
            await using var ordinary = database.CreateContext();
            await using var services = GraphWorksetModelTests.DesignServices(ordinary);
            var options = new CompiledModelCodeGenerationOptions
            {
                ContextType = typeof(NativeContext),
                ModelNamespace = "Doka.Graph.SharedReadBasis.Compact.Generated",
                Language = "C#",
                UseNullableReferenceTypes = true,
            };

            var files = services
                .GetRequiredService<ICompiledModelCodeGeneratorSelector>()
                .Select(options)
                .GenerateModel(
                    ordinary.GetService<IDesignTimeModel>()
                        .Model,
                    options);

            var actualCompiler = compiler ?? throw new InvalidOperationException("The compiler owner is absent.");
            var compilation = await actualCompiler.CompileAsync(
                files.ToDictionary(file => file.Path, file => file.Code),
                additionalReferences: null,
                assemblyName: null,
                cancellationToken: cancellationToken);

            Assert.True(compilation.ExitCode == 0, compilation.Output);
            var type = compilation
                .Load()
                .GetTypes()
                .Single(candidate => typeof(IModel).IsAssignableFrom(candidate)
                    && candidate.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static) is not null);

            compiledModel = (IModel)type.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)!
                .GetValue(null)!;
        }

        await using var context = database.CreateContext(model: compiledModel);
        await context.Database.OpenConnectionAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        if (corruptSource)
        {
            await MaintenanceFixture.ExecuteAsync(
                context,
                "UPDATE `SharedRows` SET `Id`=11,`Enabled`=0 WHERE `Partition`='ALPHA' AND `Storage`=102",
                cancellationToken);
        }

        var expected = await context
            .Set<Detail>()
            .Where(row => row.GraphId == 7 && row.Enabled)
            .Select(row => row.Id)
            .ToArrayAsync(cancellationToken);

        var binding = GraphBinding.Create(context, typeof(SharedGraph));
        var source = binding.Descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Edge);
        var adjacency = binding.Descriptor.Adjacency!;
        var role = adjacency.Tables.Single(table => table.Role is GraphAdjacencyTableRole.CompactOriginal);
        var map = new MySqlGraphMutationTable(
            context.Model.FindEntityType(role.EntityName)!,
            context.GetService<ISqlGenerationHelper>());

        var original = adjacency.Originals.Single(candidate => candidate.SourcePaths.Contains(source.Path));
        var storage = original
            .ScopedPrincipalTuple
            .Select((property, index) => (property, index))
            .Single(item => item.property.Name == nameof(Detail.Storage))
            .index;

        var physical = map.Column(original.WitnessTuple[storage].Metadata);
        var identity = $$"""{{map.Column(map.Property("S0"))}}=7 AND {{map.Column(map.Property("L0"))}}=11""";
        var graph = context
            .Graph<SharedGraph>()
            .InGraph(7L);

        var plan = await graph.PlanRebuildAsync(cancellationToken);
        await graph.RebuildAsync(cancellationToken);
        var count = await MaintenanceFixture.ScalarAsync(
            context,
            $$"""
            SELECT COUNT(*)
            FROM {{map.Address}}
            """,
            cancellationToken);

        var native = await MaintenanceFixture.ScalarAsync(
            context,
            $$"""SELECT {{physical}} FROM {{map.Address}} WHERE {{identity}}""",
            cancellationToken);

        long[] decoded = [];
        long? foreignKeys = null;

        if (corruptSource)
        {
            decoded = await context
                .Set<Detail>()
                .Where(row => row.GraphId == 7
                    && row.Id == 11
                    && row.Partition == "ALPHA")
                .OrderBy(row => row.Storage)
                .Select(row => row.Storage)
                .ToArrayAsync(cancellationToken);
        }

        // WHY: Prime the same graph/context before corruption so a cached successful report cannot hide native drift.
        var priming = corruptWitness
            ? await graph.ValidateAsync(cancellationToken)
            : null;

        if (corruptWitness)
        {
            await transaction.CommitAsync(cancellationToken);
            await MaintenanceFixture.ExecuteAsync(
                context,
                $$"""UPDATE {{map.Address}} SET {{physical}}=102 WHERE {{identity}}""",
                cancellationToken);

            foreignKeys =
                await MaintenanceFixture.ScalarAsync(context, "SELECT @@FOREIGN_KEY_CHECKS", cancellationToken);
        }

        await using var verification = corruptWitness
            ? await context.Database.BeginTransactionAsync(cancellationToken)
            : null;

        // Act
        var report = await graph.ValidateAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphRebuildReadiness.Ready, plan.Readiness);
        Assert.Equal(expected.LongLength, count);
        Assert.Equal(101L, native);
        Assert.Equal(!corruptWitness, report.IsValid);

        if (corruptSource)
        {
            Assert.Equal([100L, 100L], decoded);
        }

        if (corruptWitness)
        {
            Assert.NotNull(priming);
            Assert.True(priming.IsValid);
            Assert.Equal(1L, foreignKeys);
            Assert.Contains(report.Findings, finding => finding.Code is GraphValidationCode.DerivedState);
        }

        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Qualifies implicit presence facets before any dependent row is returned.</summary>
    [Theory]
    [MemberData(nameof(DriftCases))]
    public async Task BindScope_ActualPrimaryAndImplicitPresenceDrift_RejectBeforeDependentUse(
        string target,
        string drift
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, false, false, false, cancellationToken);
        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        var sql = drift switch
        {
            "primary" => "ALTER TABLE `SharedRows` DROP PRIMARY KEY, ADD PRIMARY KEY (`Storage`,`Partition`,`Id`)",
            "primary-prefix" => "ALTER TABLE `SharedRows` DROP PRIMARY KEY, ADD PRIMARY KEY (`Partition`(4),`Storage`)",
            "presence-width" => "ALTER TABLE `SharedRows` MODIFY `PresenceMarker` bigint NULL",
            "presence-sign" => "ALTER TABLE `SharedRows` MODIFY `PresenceMarker` int unsigned NULL",
            "presence-null" => "ALTER TABLE `SharedRows` MODIFY `PresenceMarker` int NOT NULL",
            "text-collation" => """
                ALTER TABLE `SharedRows` MODIFY `Partition` varchar(16) CHARACTER SET utf8mb4 COLLATE
                utf8mb4_bin NOT NULL
                """,
            _ => "ALTER TABLE `SharedRows` CHANGE `PresenceMarker` `UnmappedPresence` int NULL",
        };

        if (drift is "presence-null")
        {
            await MaintenanceFixture.ExecuteAsync(
                context,
                "UPDATE `SharedRows` SET `PresenceMarker`=0 WHERE `PresenceMarker` IS NULL",
                cancellationToken);
        }

        if (drift is "text-collation")
        {
            // WHY: Generated adjacency FKs otherwise reject fixture DDL before Graph observes the drift.
            // Drop only actual references to the altered column; retain every unrelated constraint.
            await DropPartitionReferencesAsync(context, cancellationToken);
        }

        await MaintenanceFixture.ExecuteAsync(context, sql, cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(SharedGraph));
        var source = binding.Descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Edge);
        var execution =
            new GraphExecutionScope(new GraphQueryOptions { MaxRetainedSearchStates = 4096 }, cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame =
            await MySqlGraphMutationScope.OpenAsync(binding, execution, boundary, cancellationToken);

        var consumed = 0;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var current = MySqlGraphWriterSourceQuery.BindScope(
                frame,
                source,
                GraphInstanceKey.Of(7L),
                MySqlGraphWriterLock.Share);

            using var rows = await current.ReadAsync(execution, 1, cancellationToken);
            consumed += rows?.Count ?? 0;
        });

        await frame.CompensateAsync(
            failure ?? throw new InvalidOperationException("Native drift was not rejected."),
            CancellationToken.None);

        // Assert
        // WHY: The diagnostic argument is evaluated even when a null result makes the type assertion fail.
        // ReSharper disable once ConstantConditionalAccessQualifier
        Assert.True(failure is GraphQueryException, failure?.ToString());
        Assert.IsType<GraphQueryException>(failure);

        if (drift is "presence-missing")
        {
            var query = Assert.IsType<GraphQueryException>(failure);
            var native = Assert.IsType<MySqlException>(query.InnerException);
            Assert.Equal(MySqlErrorCode.BadFieldError, native.ErrorCode);
            Assert.Equal(1054, native.Number);
        }

        Assert.Equal(0, consumed);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    /// <summary>Unrelated failures in the same physical source dispatch retain their native contract.</summary>
    [Theory]
    [MemberData(nameof(Populations))]
    public async Task BindScope_NativeSourceLockFailures_KeepTheOriginalDriverException(
        string target,
        bool required
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, required, false, false, cancellationToken);
        await using var writer = database.CreateContext();
        await using var held = await writer.Database.BeginTransactionAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            writer,
            "UPDATE `SharedRows` SET `Cost`=1 WHERE `Partition`='ALPHA' AND `Storage`=101",
            cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(context, "SET SESSION innodb_lock_wait_timeout = 1", cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(SharedGraph));
        var source = binding.Descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Edge);
        var execution =
            new GraphExecutionScope(new GraphQueryOptions { MaxRetainedSearchStates = 4096 }, cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame =
            await MySqlGraphMutationScope.OpenAsync(binding, execution, boundary, cancellationToken);

        var consumed = 0;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var current = MySqlGraphWriterSourceQuery.BindScope(
                frame,
                source,
                GraphInstanceKey.Of(7L),
                MySqlGraphWriterLock.Share);

            using var rows = await current.ReadAsync(execution, 1, cancellationToken);
            consumed += rows?.Count ?? 0;
        });

        await frame.CompensateAsync(
            failure
            ?? throw new InvalidOperationException("The native source lock failure was not observed."),
            CancellationToken.None);

        await held.RollbackAsync(cancellationToken);

        // Assert
        var native = Assert.IsType<MySqlException>(failure);
        Assert.Equal(MySqlErrorCode.LockWaitTimeout, native.ErrorCode);
        Assert.Equal(1205, native.Number);
        Assert.Equal(0, consumed);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    /// <summary>Protects physical rows excluded by EF population or source predicates.</summary>
    [Theory]
    [MemberData(nameof(Ranges))]
    public async Task ExecuteAsync_PhysicalRange_BlocksPresenceAndFilterChangesIncludingEmptyGaps(
        string target,
        string range
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, false, false, false, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = GraphBinding.Create(context, typeof(SharedGraph));
        var source = binding.Descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Edge);
        var execution =
            new GraphExecutionScope(new GraphQueryOptions { MaxRetainedSearchStates = 4096 }, cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame =
            await MySqlGraphMutationScope.OpenAsync(binding, execution, boundary, cancellationToken);

        var graph = source.Metadata.FindProperty(nameof(Detail.GraphId))!;
        using var physical = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            source.Metadata,
            new Dictionary<IProperty, object?>
            {
                [graph] = range is "empty"
                    ? 9L
                    : 7L,
            },
            cancellationToken);

        await using var writer = database.CreateContext();
        await writer.Database.OpenConnectionAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(writer, "SET SESSION innodb_lock_wait_timeout = 1", cancellationToken);
        var mutation = range switch
        {
            "global-hidden" => "UPDATE `SharedRows` SET `Visible`=1 WHERE `Partition`='ALPHA' AND `Storage`=105",
            "source-hidden" => "UPDATE `SharedRows` SET `Enabled`=1 WHERE `Partition`='ALPHA' AND `Storage`=104",
            "presence" => """
                UPDATE `SharedRows` SET `Cost`=0,`PresenceMarker`=1
                WHERE `Partition`='ALPHA' AND `Storage`=107
                """,
            _ => """
                INSERT INTO `SharedRows`
                (`Partition`,`Storage`,`GraphId`,`Id`,`From`,`To`,`Visible`,`Enabled`,`Cost`,`PresenceMarker`)
                VALUES ('ALPHA',201,9,101,1,2,1,1,0,1)
                """,
        };

        // Act
        var failure =
            await Record.ExceptionAsync(() => MaintenanceFixture.ExecuteAsync(writer, mutation, cancellationToken));

        // WHY: Release physical before the following parent proof/frame finalization (await
        // frame.CompleteAsync(cancellationToken);); otherwise retained child ownership changes the tested
        // completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        physical.Dispose();
        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.Equal(
            1205,
            Assert.IsType<MySqlException>(failure)
                .Number);

        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    /// <summary>Equal native tables cannot substitute another graph source or a disposed native page.</summary>
    [Theory]
    [MemberData(nameof(Populations))]
    public async Task RequireCurrent_ActualSourceAndPageOwnership_SurviveTableAliasing(
        string target,
        bool required
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, required, false, true, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(SharedGraph));
        var alias = GraphBinding.Create(context, typeof(AliasGraph));
        var source = binding.Descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Edge);
        var aliasSource = alias.Descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Edge);
        var execution =
            new GraphExecutionScope(new GraphQueryOptions { MaxRetainedSearchStates = 4096 }, cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame =
            await MySqlGraphMutationScope.OpenAsync(binding, execution, boundary, cancellationToken);

        using var guard = new MySqlGraphNativeProofGuard(frame);
        await guard.ProtectAsync(
            [
                new MySqlGraphHostDomainProtection.DomainRequest(
                    binding,
                    Assert.Single(binding.Descriptor.HostReadProofs),
                    GraphInstanceKey.Of(7L),
                    []),
            ],
            cancellationToken);

        using var scope =
            await MySqlGraphWriteProtection.InspectAsync(frame, binding, 7L, [source], guard, cancellationToken);

        using var current = scope.OpenSource(source);
        using var page = await current.ReadAsync(1, cancellationToken)
            ?? throw new InvalidOperationException("The genuine shared source page is absent.");

        var native = page.NativePage;
        await page.EnsureNativeRelationAsync(cancellationToken);
        using var direct = MySqlGraphDirectQuery.Create(
            frame,
            binding.Descriptor,
            source,
            page.NativeRelation.Query,
            MySqlGraphSourceQuery.Locator(source),
            1);

        await using var command = direct.CreateDbCommand();

        // Act
        // WHY: Record.Exception completes this check before the captured frame or other live callback owners are
        // disposed.
        // ReSharper disable once AccessToDisposedClosure
        var foreignPage = Record.Exception(() => native.RequireCurrent(frame, aliasSource));

        // WHY: Record.Exception completes this check before the captured frame or other live callback owners are
        // disposed.
        // ReSharper disable once AccessToDisposedClosure
        var foreignRoot = Record.Exception(() => page.Root.ValidateOwner(

            // ReSharper disable once AccessToDisposedClosure
            frame,
            aliasSource,
            GraphInstanceKey.Of(7L),

            // ReSharper disable once AccessToDisposedClosure
            scope.Protection));

        // WHY: Close page before reusing the same native command/connection for var disposedPage =
        // Record.Exception(() => native.RequireCurrent(frame, source));; delaying closure to lexical scope exit would
        // leave a native reader active.
        // ReSharper disable once DisposeOnUsingVariable
        page.Dispose();

        // WHY: Record.Exception completes this check before the captured frame or other live callback owners are
        // disposed.
        // ReSharper disable once AccessToDisposedClosure
        var disposedPage = Record.Exception(() => native.RequireCurrent(frame, source));

        // WHY: Close current and scope before reusing the same native command/connection for var disposedScope =
        // Record.Exception(() => scope.OpenSource(source));; delaying closure to lexical scope exit would leave a
        // native reader active.
        // ReSharper disable once DisposeOnUsingVariable
        current.Dispose();

        // ReSharper disable once DisposeOnUsingVariable
        scope.Dispose();

        // WHY: The closed source scope is intentionally accessed to verify that it rejects later source opens.
        // ReSharper disable once AccessToDisposedClosure
        var disposedScope = Record.Exception(() => scope.OpenSource(source));

        // WHY: The explicit release of direct creates the expired/released-owner state tested by the following
        // operation (await CompleteGuardAsync(frame, guard, cancellationToken);); automatic scope cleanup occurs too
        // late.
        // ReSharper disable once DisposeOnUsingVariable
        direct.Dispose();
        await CompleteGuardAsync(frame, guard, cancellationToken);
        command.CommandText = $$"""EXPLAIN FORMAT=JSON {{command.CommandText}}""";
        var json = await MySqlExplainFacts.ReadLinearJsonAsync(command, cancellationToken);
        using var plan = JsonDocument.Parse(json);
        var tables = PlanTables(plan.RootElement)
            .ToArray();

        // Assert
        Assert.NotNull(foreignPage);
        Assert.NotNull(foreignRoot);
        Assert.NotNull(disposedPage);
        Assert.IsType<ObjectDisposedException>(disposedScope);
        Assert.Contains(
            tables,
            table => table.TryGetProperty("key", out var key)
                && key.GetString() == "PRIMARY"
                && table.TryGetProperty("used_key_parts", out var parts)
                && parts
                    .EnumerateArray()
                    .Select(part => part.GetString())
                    .SequenceEqual(["Partition", "Storage"])
                && table.TryGetProperty("access_type", out var access)
                && access.GetString() is "const" or "eq_ref" or "ref" or "range");

        Assert.Contains("LIMIT", command.CommandText, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    /// <summary>Preserves the originating failure and releases native readers and finite state.</summary>
    [Theory]
    [MemberData(nameof(Failures))]
    public async Task OpenSource_FailedSharedPage_PreservesFailureAndClosesEveryOwnedResource(
        string target,
        string stage
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, false, false, false, cancellationToken);
        using var interrupted = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var fault = new SourceFault(stage, interrupted);
        await using var context = database.CreateContext(interceptor: fault);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(SharedGraph));
        var source = binding.Descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Edge);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 4096 },
            interrupted.Token);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            interrupted.Token);

        using var scope = await MySqlGraphWriteProtection.InspectAsync(
            frame,
            binding,
            7L,
            [source],
            null,
            interrupted.Token);

        var properties = new[] { source.Metadata.FindProperty(nameof(Detail.Payload))! };
        fault.Armed = true;
        s_conversionFailure.Value = stage is "converter"
            ? fault.Failure
            : null;

        Exception? failure;

        // Act
        try
        {
            failure = await Record.ExceptionAsync(async () =>
            {
                using var current = scope.OpenSource(source, properties);
                using var page = await current.ReadAsync(1, interrupted.Token);
            });
        }
        finally
        {
            s_conversionFailure.Value = null;
            fault.Armed = false;

            // WHY: Release scope before the following parent proof/frame finalization (await frame.CompensateAsync();
            // otherwise retained child ownership changes the tested completion/accounting boundary.
            // ReSharper disable once DisposeOnUsingVariable
            scope.Dispose();
        }

        await frame.CompensateAsync(
            failure ?? throw new InvalidOperationException("The source fault was lost."),
            CancellationToken.None);

        // Assert
        if (stage is "cancel")
        {
            Assert.Equal(
                interrupted.Token,
                Assert.IsType<OperationCanceledException>(failure, exactMatch: false)
                    .CancellationToken);
        }
        else
        {
            Assert.Same(fault.Failure, failure);
        }

        Assert.True(fault.Reached || stage is "converter");
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.False(boundary.EffectsMayHaveDispatched);
    }

    /// <summary>Independent predicate roots require their own complete actual protected union.</summary>
    [Theory]
    [MemberData(nameof(DependencyCases))]
    public async Task InspectShape_IndependentSourcePredicates_ConsumeTheActualDeclaredUnion(
        string target,
        string coverage
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(
            target,
            false,
            false,
            true,
            cancellationToken,
            dependencies: true,
            coverDependency: coverage is not "missing-union");

        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        if (coverage is "stale")
        {
            _ = await context
                .Set<Owner>()
                .Select(row => row.Version)
                .ToListAsync(cancellationToken);

            await using var writer = database.CreateContext();
            await writer.Database.OpenConnectionAsync(cancellationToken);
            await MaintenanceFixture.ExecuteAsync(
                writer,
                "UPDATE `SharedOwners` SET `Version`='changed-before-protection' WHERE `Id`=7",
                cancellationToken);
        }

        var binding = GraphBinding.Create(context, typeof(SharedGraph));
        var source = binding.Descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Edge);
        var execution =
            new GraphExecutionScope(new GraphQueryOptions { MaxRetainedSearchStates = 4096 }, cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame =
            await MySqlGraphMutationScope.OpenAsync(binding, execution, boundary, cancellationToken);

        List<long> ids = [];
        using var guard = new MySqlGraphNativeProofGuard(frame);

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            _ = MySqlGraphWriterSourceQuery.InspectShape(binding, source);
            await guard.ProtectAsync(
                [
                    new MySqlGraphHostDomainProtection.DomainRequest(
                        binding,
                        Assert.Single(binding.Descriptor.HostReadProofs),
                        GraphInstanceKey.Of(7L),
                        []),
                ],
                cancellationToken);

            using var scope =
                await MySqlGraphWriteProtection.InspectAsync(frame, binding, 7L, [source], guard, cancellationToken);

            using var current = scope.OpenSource(source);
            using var page = await current.ReadAsync(8, cancellationToken)
                ?? throw new InvalidOperationException("The covered dependency source is absent.");

            for (var index = 0; index < page.Count; index++)
            {
                ids.Add((long)page.Root.Value(page[index], source.Metadata.FindProperty(nameof(Detail.Id))!)!);
            }
        });

        if (failure is null)
        {
            await CompleteGuardAsync(frame, guard, cancellationToken);
        }
        else
        {
            await frame.CompensateAsync(failure, CancellationToken.None);
        }

        // WHY: The Act phase deliberately closes guard before if (coverage is "complete") and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        guard.Dispose();

        // Assert
        if (coverage is "complete")
        {
            Assert.Null(failure);
            Assert.Equal([11L, 13L], ids.Order());
        }
        else
        {
            Assert.NotNull(failure);
            Assert.Empty(ids);
        }

        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    /// <summary>Native original binders retain the actual row, page and scalar-loan boundaries.</summary>
    [Theory]
    [MemberData(nameof(Populations))]
    public async Task NativeInputs_CurrentOriginalNativeInputs_RejectForeignRowsAndExpiredOwners(
        string target,
        bool required
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, required, false, false, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(SharedGraph));
        var source = binding.Descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Edge);
        var execution =
            new GraphExecutionScope(new GraphQueryOptions { MaxRetainedSearchStates = 4096 }, cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame =
            await MySqlGraphMutationScope.OpenAsync(binding, execution, boundary, cancellationToken);

        using var scope =
            await MySqlGraphWriteProtection.InspectAsync(frame, binding, 7L, [source], null, cancellationToken);

        using var current = scope.OpenSource(source);
        using var other = scope.OpenSource(source);
        using var page = await current.ReadAsync(1, cancellationToken)
            ?? throw new InvalidOperationException("The genuine current original page is absent.");

        using var second = await other.ReadAsync(1, cancellationToken)
            ?? throw new InvalidOperationException("The independent current original page is absent.");

        var row = page[0];
        var inputs = page.NativeInputs(row);
        List<MySqlGraphParameter> parameters = [];
        var observation = frame.BeginNativeScalarObservation(cancellationToken);

        // Act
        // WHY: Record.Exception completes this borrowed-row check before its captured pages and source scope are
        // disposed.
        // ReSharper disable once AccessToDisposedClosure
        var foreign = Record.Exception(() => page.NativeInputs(

            // ReSharper disable once AccessToDisposedClosure
            second[0]));

        _ = scope.Protection.BindStoredOriginalSql(page, row, parameters, observation);
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        var storage = MySqlGraphCommand.BindNativeParameter(command, parameters[1]);
        observation.Dispose();

        // WHY: Record.Exception completes this borrowed-row check before its captured pages and source scope are
        // disposed.
        // ReSharper disable once AccessToDisposedClosure
        var staleLoan = Record.Exception(() => scope.Protection.BindStoredOriginalSql(

            // WHY: Record.Exception completes this borrowed-row check before its captured pages and source scope are
            // disposed.
            // ReSharper disable once AccessToDisposedClosure
            page,
            row,

            // WHY: Keep a fresh concrete List at this argument's evaluation point in the stale-loan probe.
            // ReSharper disable once UseCollectionExpression
            new List<MySqlGraphParameter>(),
            observation));

        // WHY: Release page before the following parent proof/frame finalization (var expired =
        // Record.Exception(inputs.RequireCurrent);); otherwise retained child ownership changes the tested
        // completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        page.Dispose();
        var expired = Record.Exception(inputs.RequireCurrent);

        // WHY: Release second, other, current and scope before the following parent proof/frame finalization (await
        // frame.CompleteAsync(cancellationToken);); otherwise retained child ownership changes the tested
        // completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        second.Dispose();

        // ReSharper disable once DisposeOnUsingVariable
        other.Dispose();

        // ReSharper disable once DisposeOnUsingVariable
        current.Dispose();

        // ReSharper disable once DisposeOnUsingVariable
        scope.Dispose();
        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.IsType<InvalidOperationException>(foreign);
        Assert.Equal(101L, storage.Value);
        Assert.IsType<GraphMutationRejectedException>(staleLoan);
        Assert.IsType<ObjectDisposedException>(expired);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.False(boundary.EffectsMayHaveDispatched);
    }

    /// <summary>Cold capture and real generated publication retain the same implicit mapped presence inputs.</summary>
    [Theory]
    [MemberData(nameof(Populations))]
    public async Task CompileAsync_GeneratedModels_PreserveActualOptionalPresenceFacts(
        string target,
        bool required
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, required, false, true, cancellationToken, filters: false);
        await using var ordinary = database.CreateContext();
        var descriptor = GraphModelMapping.Get(ordinary.Model, typeof(SharedGraph));
        var source = descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Edge);
        var expected = GraphModelFactSelection
            .ImplicitPresenceProperties(source.Metadata)
            .Select(property => property.Name)
            .Order(StringComparer.Ordinal)
            .ToArray();

        await using var services = GraphWorksetModelTests.DesignServices(ordinary);
        using var compiler = new GraphCompilerDriver();
        var options = new CompiledModelCodeGenerationOptions
        {
            ContextType = typeof(NativeContext),
            ModelNamespace = "Doka.Graph.SharedReadBasis.Generated",
            Language = "C#",
            UseNullableReferenceTypes = true,
        };

        var generated = services
            .GetRequiredService<ICompiledModelCodeGeneratorSelector>()
            .Select(options)
            .GenerateModel(
                ordinary.GetService<IDesignTimeModel>()
                    .Model,
                options);

        // Act
        var compilation = await compiler.CompileAsync(
            generated.ToDictionary(file => file.Path, file => file.Code),
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: cancellationToken);

        Assert.True(compilation.ExitCode == 0, compilation.Output);
        var generatedType = compilation
            .Load()
            .GetTypes()
            .Single(type => typeof(IModel).IsAssignableFrom(type)
                && type.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static) is not null);

        var model = (IModel)generatedType.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)!
            .GetValue(null)!;

        await using var compiled = database.CreateContext(model: model);
        var restored = GraphModelMapping.Get(compiled.Model, typeof(SharedGraph));
        var restoredSource = restored.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Edge);
        MySqlGraphWriterSourceQuery.ValidateShape(restoredSource);
        await using var transaction = await compiled.Database.BeginTransactionAsync(cancellationToken);
        await compiled
            .Graph<SharedGraph>()
            .InGraph(7L)
            .RebuildAsync(cancellationToken);

        var report = await compiled
            .Graph<SharedGraph>()
            .InGraph(7L)
            .ValidateAsync(cancellationToken);

        // Assert
        Assert.Equal(
            expected,
            GraphModelFactSelection
                .ImplicitPresenceProperties(restoredSource.Metadata)
                .Select(property => property.Name)
                .Order(StringComparer.Ordinal));

        Assert.All(
            expected,
            name => Assert.Contains(
                restored.NativeFacts!.Properties,
                fact => fact.EntityName == restoredSource.Metadata.Name && fact.PropertyName == name));

        Assert.Equal(!required, expected.Contains(nameof(Detail.PresenceMarker)));
        Assert.True(report.IsValid);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Actual runtime context values remain part of the exact EF root used by current source reads.</summary>
    [Theory]
    [MemberData(nameof(Populations))]
    public async Task BindScope_RuntimeNamed_FiltersPreserveTheExecutingContextValue(
        string target,
        bool otherGraph
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, false, false, true, cancellationToken);
        var options = new DbContextOptionsBuilder<FilteredContext>();
        database.ConfigureOptions(options, false, true);
        await using var context = new FilteredContext(options.Options)
        {
            CurrentGraph = otherGraph
                ? 8L
                : 7L,
        };

        database.TrackContext(context);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var expected = await context
            .Set<Detail>()
            .Where(row => row.GraphId == 7 && row.Enabled)
            .OrderBy(row => row.Id)
            .Select(row => row.Id)
            .ToListAsync(cancellationToken);

        var binding = GraphBinding.Create(context, typeof(SharedGraph));
        var source = binding.Descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Edge);
        var execution =
            new GraphExecutionScope(new GraphQueryOptions { MaxRetainedSearchStates = 4096 }, cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame =
            await MySqlGraphMutationScope.OpenAsync(binding, execution, boundary, cancellationToken);

        List<long> actual = [];

        // Act
        using (var current = MySqlGraphWriterSourceQuery.BindScope(
            frame,
            source,
            GraphInstanceKey.Of(7L),
            MySqlGraphWriterLock.Share))
        {
            using var rows = await current.ReadAsync(execution, 8, cancellationToken);

            if (rows is not null)
            {
                actual.AddRange(
                    rows.Rows.Select(row => (long)current.Value(
                        row,
                        source.Metadata.FindProperty(nameof(Detail.Id))!)!));
            }
        }

        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.Equal(
            otherGraph
                ? []
                : new long[] { 11, 12, 13 },
            expected);

        Assert.Equal(expected, actual.Order());
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    /// <summary>Keeps every physical PK coordinate and the separately requested graph scope.</summary>
    [Theory]
    [MemberData(nameof(PointCases))]
    public async Task BindAddress_CompleteNativePoints_PreserveCollationAndGraphScope(
        string target,
        string point
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, false, false, false, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(SharedGraph));
        var source = binding.Descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Edge);
        var execution =
            new GraphExecutionScope(new GraphQueryOptions { MaxRetainedSearchStates = 4096 }, cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame =
            await MySqlGraphMutationScope.OpenAsync(binding, execution, boundary, cancellationToken);

        var locator = MySqlGraphSourceQuery.Locator(source);
        List<long> ids = [];

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var current = MySqlGraphWriterSourceQuery.BindAddress(
                frame,
                source,
                GraphInstanceKey.Of(7L),
                point is "partial"
                    ? [locator[0]]
                    : locator,
                point is "partial"
                    ? ["alpha"]
                    :
                    [
                        "alpha", point is "foreign-graph"
                            ? 106L
                            : 101L,
                    ],
                MySqlGraphWriterLock.Share);

            using var rows = await current.ReadAsync(execution, 1, cancellationToken);

            if (rows is not null)
            {
                ids.AddRange(
                    rows.Rows.Select(row => (long)current.Value(
                        row,
                        source.Metadata.FindProperty(nameof(Detail.Id))!)!));
            }
        });

        if (failure is null)
        {
            await frame.CompleteAsync(cancellationToken);
        }
        else
        {
            await frame.CompensateAsync(failure, CancellationToken.None);
        }

        // Assert
        if (point is "partial")
        {
            Assert.IsType<GraphQueryException>(failure);
        }
        else
        {
            Assert.Null(failure);
        }

        Assert.Equal(
            point is "native-ci"
                ? [11L]
                : Array.Empty<long>(),
            ids);

        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    /// <summary>A raw-only read drain cannot qualify decoded ordinary positions or owner-stamp addresses.</summary>
    [Theory]
    [MemberData(nameof(Populations))]
    public async Task DrainAsync_LossyReadLocators_DoNotQualifyDecodedKeyConsumers(
        string target,
        bool required
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, required, false, true, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(SharedGraph));
        var source = binding.Descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Edge);
        var execution =
            new GraphExecutionScope(new GraphQueryOptions { MaxRetainedSearchStates = 4096 }, cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame =
            await MySqlGraphMutationScope.OpenAsync(binding, execution, boundary, cancellationToken);

        using var guard = new MySqlGraphNativeProofGuard(frame);
        await guard.ProtectAsync(
            [
                new MySqlGraphHostDomainProtection.DomainRequest(
                    binding,
                    Assert.Single(binding.Descriptor.HostReadProofs),
                    GraphInstanceKey.Of(7L),
                    []),
            ],
            cancellationToken);

        var root = MySqlGraphSourceQuery.Root(context, source, GraphInstanceKey.Of(7L));
        var range = new MySqlGraphHostProofStore.Range(
            binding,
            source.Metadata,
            new Dictionary<IProperty, object?> { [source.Metadata.FindProperty(nameof(Detail.GraphId))!] = 7L });

        var component = new MySqlGraphHostProofStore.Component(
            range,
            source.Metadata.FindProperty(nameof(Detail.Cost))!,
            root);

        // Act
        await range.DrainAsync(frame, cancellationToken);

        // WHY: Record.Exception completes this stale-locator check while the captured frame remains owned.
        // ReSharper disable once AccessToDisposedClosure
        var ordinary = Record.Exception(() => MySqlGraphWriterSourceQuery.After(root, frame, source, null));
        var owner = await Record.ExceptionAsync(async () => await component.ReadCurrentAsync(frame, cancellationToken));
        await CompleteGuardAsync(frame, guard, cancellationToken);

        // Assert
        Assert.IsType<GraphQueryException>(ordinary);
        Assert.IsType<GraphQueryException>(owner);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Cancellation of a genuinely returned pending source reader closes its actual native owner.</summary>
    [Theory]
    [MemberData(nameof(Populations))]
    public async Task WaitAsync_PendingSharedReaderCancellation_PreservesOwnership(
        string target,
        bool required
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, required, false, false, cancellationToken);
        var barrier = new SourceBarrier();
        await using var context = database.CreateContext(interceptor: barrier);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        using var interrupted = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(SharedGraph));
        var source = binding.Descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Edge);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 4096 },
            interrupted.Token);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            interrupted.Token);

        using var scope = await MySqlGraphWriteProtection.InspectAsync(
            frame,
            binding,
            7L,
            [source],
            null,
            interrupted.Token);

        using var current = scope.OpenSource(source);
        barrier.Armed = true;
        var pending = current
            .ReadAsync(1, interrupted.Token)
            .AsTask();

        // WHY: Arrange declares the results that Act assigns, partly inside try blocks or closures, and Assert reads.
        // ReSharper disable once JoinDeclarationAndInitializer
        Exception? failure;

        // Act
        try
        {
            await barrier.Reached.WaitAsync(cancellationToken);
            Assert.False(pending.IsCompleted);
            Assert.True(database.Probe.OpenReaders > 0);

            // WHY: The test synchronously interrupts the pending native actor before releasing or inspecting cleanup.
            // ReSharper disable once MethodHasAsyncOverload
            interrupted.Cancel();
        }
        finally
        {
            barrier.Release();
        }

        failure = await Record.ExceptionAsync(async () =>
        {
            using var page = await pending;
        });

        // WHY: Release current and scope before the following parent proof/frame finalization (await
        // frame.CompensateAsync(); otherwise retained child ownership changes the tested completion/accounting
        // boundary.
        // ReSharper disable once DisposeOnUsingVariable
        current.Dispose();

        // ReSharper disable once DisposeOnUsingVariable
        scope.Dispose();
        await frame.CompensateAsync(
            failure ?? throw new InvalidOperationException("Pending cancellation was lost."),
            CancellationToken.None);

        // Assert
        Assert.Equal(
            interrupted.Token,
            Assert.IsType<OperationCanceledException>(failure, exactMatch: false)
                .CancellationToken);

        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    /// <summary>A source used only inside membership still requires fresh presence facts after native MDL.</summary>
    [Theory]
    [MemberData(nameof(Populations))]
    public async Task InspectAsync_MembershipOnlySource_RequiresFreshNativePresenceFacts(
        string target,
        bool drift
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, false, false, false, cancellationToken);
        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);

        if (drift)
        {
            await MaintenanceFixture.ExecuteAsync(
                context,
                "ALTER TABLE `SharedRows` MODIFY `PresenceMarker` int unsigned NULL",
                cancellationToken);
        }

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(SharedGraph));
        var source = binding.Descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Edge);
        var execution =
            new GraphExecutionScope(new GraphQueryOptions { MaxRetainedSearchStates = 4096 }, cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame =
            await MySqlGraphMutationScope.OpenAsync(binding, execution, boundary, cancellationToken);

        List<int> admitted = [];
        var composed = false;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var scope =
                await MySqlGraphWriteProtection.InspectAsync(frame, binding, 7L, [source], null, cancellationToken);

            using var current = scope.OpenSource(source);
            var inner = current.CurrentQuery();
            var edge = Expression.Parameter(inner.ElementType, "membershipEdge");
            var node = Expression.Parameter(typeof(Node), "membershipNode");
            var match = Expression.Equal(
                Expression.Property(edge, nameof(Detail.From)),
                Expression.Property(node, nameof(Node.Id)));

            var nodes = MySqlGraphSourceQuery.Where(
                context.Set<Node>(),
                Expression.Lambda(
                    MySqlGraphSourceQuery.Any(inner, Expression.Lambda(match, edge)),
                    node));

            var selected = MySqlGraphSourceQuery.Select<int>(
                nodes,
                Expression.Lambda(Expression.Property(node, nameof(Node.Id)), node));

            composed = true;
            using var rows = await MySqlGraphRows<int>.ReadAsync(
                selected,
                execution,
                8,
                lease: frame.Lease,
                cancellationToken: cancellationToken);

            if (rows is not null)
            {
                admitted.AddRange(rows.Rows);
            }
        });

        if (failure is null)
        {
            await frame.CompleteAsync(cancellationToken);
        }
        else
        {
            await frame.CompensateAsync(failure, CancellationToken.None);
        }

        // Assert
        if (drift)
        {
            Assert.IsType<GraphQueryException>(failure);
            Assert.False(composed);
            Assert.Empty(admitted);
        }
        else
        {
            Assert.Null(failure);
            Assert.True(composed);
            Assert.Equal([1], admitted);
        }

        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    /// <summary>Native baseline address batches cannot outlive or substitute their genuine producing page.</summary>
    [Theory]
    [MemberData(nameof(Populations))]
    public async Task ObserveSourceBeforeAsync_NativeBaselineAddresses_RejectDisposedAndOtherGenuinePages(
        string target,
        bool otherPage
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, false, false, true, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(SharedGraph));
        var source = binding.Descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Edge);
        var execution =
            new GraphExecutionScope(new GraphQueryOptions { MaxRetainedSearchStates = 4096 }, cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame =
            await MySqlGraphMutationScope.OpenAsync(binding, execution, boundary, cancellationToken);

        using var guard = new MySqlGraphNativeProofGuard(frame);
        await guard.ProtectAsync(
            [
                new MySqlGraphHostDomainProtection.DomainRequest(
                    binding,
                    Assert.Single(binding.Descriptor.HostReadProofs),
                    GraphInstanceKey.Of(7L),
                    []),
            ],
            cancellationToken);

        using var scope =
            await MySqlGraphWriteProtection.InspectAsync(frame, binding, 7L, [source], guard, cancellationToken);

        using var current = scope.OpenSource(source);
        using var page = await current.ReadAsync(1, cancellationToken)
            ?? throw new InvalidOperationException("The genuine native address page is absent.");

        var first = MySqlGraphHostDomainProtection.SourceAddress.FromNative(frame, binding, page.NativePage, 0);
        List<MySqlGraphHostDomainProtection.SourceAddress> addresses = [first];
        using var next = otherPage
            ? scope.OpenSource(source)
            : null;

        using var second = next is null
            ? null
            : await next.ReadAsync(1, cancellationToken);

        if (otherPage)
        {
            Assert.NotNull(second);
            addresses.Add(
                MySqlGraphHostDomainProtection.SourceAddress.FromNative(
                    frame,
                    binding,
                    second.NativePage,
                    0));
        }
        else
        {
            // WHY: Page is explicitly released at the selected test transition and again on the final
            // cleanup/idempotence path (2 source call sites); keep the transition and the failure-path using owner.
            // ReSharper disable once DisposeOnUsingVariable
            page.Dispose();
        }

        var read = await guard.OpenSourceReadAsync(scope.Protection, source, cancellationToken);
        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            using var before = await guard.ObserveSourceBeforeAsync(read, addresses, cancellationToken);
        });

        // WHY: Release second and next before the following parent proof/frame finalization (page.Dispose(););
        // otherwise retained child ownership changes the tested completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        second?.Dispose();

        // ReSharper disable once DisposeOnUsingVariable
        next?.Dispose();

        // WHY: Page is explicitly released at the selected test transition and again on the final cleanup/idempotence
        // path (2 source call sites); keep the transition and the failure-path using owner.
        // ReSharper disable once DisposeOnUsingVariable
        page.Dispose();

        // WHY: Release current, scope and guard before the following parent proof/frame finalization (await
        // frame.CompensateAsync(); otherwise retained child ownership changes the tested completion/accounting
        // boundary.
        // ReSharper disable once DisposeOnUsingVariable
        current.Dispose();

        // ReSharper disable once DisposeOnUsingVariable
        scope.Dispose();

        // ReSharper disable once DisposeOnUsingVariable
        guard.Dispose();
        await frame.CompensateAsync(
            failure
            ?? throw new InvalidOperationException("The native input was not rejected."),
            CancellationToken.None);

        // Assert
        if (otherPage)
        {
            Assert.IsType<GraphMutationRejectedException>(failure);
        }
        else
        {
            Assert.IsType<ObjectDisposedException>(failure);
        }

        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Parameters.Any(parameter =>
                parameter.Name.Contains("source_address_", StringComparison.Ordinal)));

        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    /// <summary>Nullable unshared columns contribute an OR group alongside the required-column conjunction.</summary>
    [Theory]
    [MemberData(nameof(Populations))]
    public async Task InspectAsync_NullableUnsharedPresence_MatchesTheOrdinaryEfSource(
        string target,
        bool configured
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database =
            await CreateAsync(target, false, false, configured, cancellationToken, nullablePresence: true);

        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var expected = await context
            .Set<Detail>()
            .Where(row => row.GraphId == 7 && row.Enabled)
            .OrderBy(row => row.Id)
            .Select(row => new object?[] { row.Id, row.Payload })
            .ToListAsync(cancellationToken);

        var binding = GraphBinding.Create(context, typeof(SharedGraph));
        var source = binding.Descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Edge);
        var execution =
            new GraphExecutionScope(new GraphQueryOptions { MaxRetainedSearchStates = 4096 }, cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame =
            await MySqlGraphMutationScope.OpenAsync(binding, execution, boundary, cancellationToken);

        using var guard = configured
            ? new MySqlGraphNativeProofGuard(frame)
            : null;

        if (guard is not null)
        {
            await guard.ProtectAsync(
                [
                    new MySqlGraphHostDomainProtection.DomainRequest(
                        binding,
                        Assert.Single(binding.Descriptor.HostReadProofs),
                        GraphInstanceKey.Of(7L),
                        []),
                ],
                cancellationToken);
        }

        var properties = new[]
        {
            source.Metadata.FindProperty(nameof(Detail.Id))!, source.Metadata.FindProperty(nameof(Detail.Payload))!,
        };

        List<object?[]> actual = [];

        // Act
        using (var scope =
            await MySqlGraphWriteProtection.InspectAsync(frame, binding, 7L, [source], guard, cancellationToken))
        {
            using var current = scope.OpenSource(source, properties);
            using var page = await current.ReadAsync(8, cancellationToken)
                ?? throw new InvalidOperationException("The nullable-presence source is absent.");

            for (var index = 0; index < page.Count; index++)
            {
                actual.Add(
                    properties
                        .Select(property => page.Root.Value(page[index], property))

                        // WHY: Keep this eager materialization explicit instead of using a spread.
                        // ReSharper disable once UseCollectionExpression
                        .ToArray());
            }
        }

        await CompleteGuardAsync(frame, guard, cancellationToken);

        // Assert
        Assert.Equal([11L, 12L, 13L], expected.Select(row => (long)row[0]!));
        Assert.Equal(expected.Count, actual.Count);
        actual = actual
            .OrderBy(row => (long)row[0]!)

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToList();

        for (var index = 0; index < expected.Count; index++)
        {
            Assert.Equal(expected[index], actual[index]);
        }

        var presence = GraphModelFactSelection.ImplicitPresence(source.Metadata);
        Assert.Equal(
            "NullablePresence",
            Assert.Single(presence.AnyNonNull)
                .Name);

        Assert.DoesNotContain(
            presence.Required,
            property => property.Name is nameof(Detail.Cost)
                or nameof(Detail.PresenceMarker));

        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    private static IEnumerable<JsonElement> PlanTables(
        JsonElement value
    )
    {
        if (value.ValueKind is JsonValueKind.Object)
        {
            if (value.TryGetProperty("table_name", out _))
            {
                yield return value;
            }

            // WHY: Walk the JSON element enumerator directly while recursively yielding tables from the same document.
            // ReSharper disable once ForeachCanBePartlyConvertedToQueryUsingAnotherGetEnumerator
            foreach (var property in value.EnumerateObject())
            {
                foreach (var table in PlanTables(property.Value))
                {
                    yield return table;
                }
            }
        }
        else if (value.ValueKind is JsonValueKind.Array)
        {
            // WHY: Walk the JSON element enumerator directly while recursively yielding tables from the same document.
            // ReSharper disable once ForeachCanBePartlyConvertedToQueryUsingAnotherGetEnumerator
            foreach (var item in value.EnumerateArray())
            {
                foreach (var table in PlanTables(item))
                {
                    yield return table;
                }
            }
        }
    }

    private async Task<NativeDatabase> CreateAsync(
        string target,
        bool required,
        bool principal,
        bool configured,
        CancellationToken cancellationToken,
        bool dependencies = false,
        bool coverDependency = true,
        bool filters = true,
        bool nullablePresence = false,
        bool compactOriginals = false
    )
    {
        var database = await _servers.CreateDatabaseAsync(
            target,
            model => Configure(
                model,
                required,
                principal,
                configured,
                dependencies,
                coverDependency,
                filters,
                nullablePresence,
                compactOriginals),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        try
        {
            await using var context = database.CreateContext();
            await context.Database.OpenConnectionAsync(cancellationToken);
            await MaintenanceFixture.ExecuteAsync(
                context,
                "INSERT INTO `SharedOwners` (`Id`,`Version`,`Incarnation`) VALUES (7,'initial',1001),(8,'other',2001)",
                cancellationToken);

            await MaintenanceFixture.ExecuteAsync(
                context,
                "INSERT INTO `SharedNodes` (`Id`,`GraphId`) VALUES (1,7),(2,7),(3,8),(4,8)",
                cancellationToken);

            if (nullablePresence)
            {
                await MaintenanceFixture.ExecuteAsync(
                    context,
                    """
                    INSERT INTO `SharedRows`
                    (`Partition`,`Storage`,`GraphId`,`Id`,`From`,`To`,`Visible`,`Enabled`,
                    `NullablePresence`,`SharedPayload`)
                    VALUES ('ALPHA',101,7,11,1,2,1,1,1,NULL),('ALPHA',102,7,12,1,2,1,1,1,8),
                    ('BETA',101,7,13,1,2,1,1,1,NULL),('ALPHA',104,7,91,1,2,1,0,1,NULL),
                    ('ALPHA',105,7,92,1,2,0,1,1,NULL),('ALPHA',106,8,93,3,4,1,1,1,NULL)
                    """,
                    cancellationToken);
            }
            else
            {
                await MaintenanceFixture.ExecuteAsync(
                    context,
                    """
                    INSERT INTO `SharedRows`
                    (`Partition`,`Storage`,`GraphId`,`Id`,`From`,`To`,`Visible`,`Enabled`,`Cost`,
                    `PresenceMarker`,`SharedPayload`)
                    VALUES ('ALPHA',101,7,11,1,2,1,1,0,1,NULL),('ALPHA',102,7,12,1,2,1,1,0,1,8),
                    ('BETA',101,7,13,1,2,1,1,0,1,NULL),('ALPHA',104,7,91,1,2,1,0,0,1,NULL),
                    ('ALPHA',105,7,92,1,2,0,1,0,1,NULL),('ALPHA',106,8,93,3,4,1,1,0,1,NULL)
                    """,
                    cancellationToken);
            }

            if (!required)
            {
                await MaintenanceFixture.ExecuteAsync(
                    context,
                    """
                    INSERT INTO `SharedRows`
                    (`Partition`,`Storage`,`GraphId`,`Id`,`From`,`To`,`Visible`,`Enabled`,`SharedPayload`)
                    VALUES ('ALPHA',107,7,94,1,2,1,1,99)
                    """,
                    cancellationToken);
            }

            if (dependencies)
            {
                await MaintenanceFixture.ExecuteAsync(
                    context,
                    """
                    INSERT INTO `SharedRules` (`Id`,`GraphId`,`Partition`,`Storage`,`Enabled`,`Visible`)
                    VALUES (1,7,'ALPHA',101,1,1),(2,7,'ALPHA',102,1,0),(3,7,'BETA',101,1,1)
                    """,
                    cancellationToken);
            }

            return database;
        }
        catch
        {
            await database.DisposeAsync();

            throw;
        }
    }

    private static void Configure(
        ModelBuilder model,
        bool required,
        bool principal,
        bool configured,
        bool dependencies = false,
        bool coverDependency = true,
        bool filters = true,
        bool nullablePresence = false,
        bool compactOriginals = false
    )
    {
        model
            .HasCharSet("utf8mb4")
            .UseCollation("utf8mb4_unicode_ci");

        model
            .Entity<Owner>()
            .ToTable("SharedOwners")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<Owner>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<Owner>()
            .Property(row => row.Version)
            .HasMaxLength(80);

        model
            .Entity<Node>()
            .ToTable("SharedNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<Node>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<Principal>()
            .ToTable("SharedRows")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.Partition,
                row.Storage,
            });

        model
            .Entity<Detail>()
            .ToTable("SharedRows")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.Partition,
                row.Storage,
            });

        model
            .Entity<Principal>()
            .Property(row => row.Partition)
            .HasMaxLength(16);

        model
            .Entity<Detail>()
            .Property(row => row.Partition)
            .HasMaxLength(16);

        model
            .Entity<Principal>()
            .Property(row => row.Storage)
            .ValueGeneratedNever()
            .HasConversion(new ValueConverter<long, long>(value => value, value => 100L));

        model
            .Entity<Detail>()
            .Property(row => row.Storage)
            .ValueGeneratedNever()
            .HasConversion(new ValueConverter<long, long>(value => value, value => 100L));

        model
            .Entity<Principal>()
            .Property(row => row.Payload)
            .HasColumnName("SharedPayload")
            .HasConversion(new PrincipalPayloadConverter());

        model
            .Entity<Detail>()
            .Property(row => row.Payload)
            .HasColumnName("SharedPayload")
            .HasConversion(new NullPayloadConverter());

        model
            .Entity<Principal>()
            .Property<int?>("payload")
            .HasColumnName("CasePayload");

        model
            .Entity<Detail>()
            .Property<int?>("payload")
            .HasColumnName("CasePayload");

        if (nullablePresence)
        {
            model
                .Entity<Detail>()
                .Ignore(row => row.Cost);

            model
                .Entity<Detail>()
                .Ignore(row => row.PresenceMarker);

            model
                .Entity<Detail>()
                .Property<int?>("NullablePresence");
        }

        model
            .Entity<Principal>()
            .HasOne(row => row.Detail)
            .WithOne()
            .HasForeignKey<Detail>(row => new
            {
                row.Partition,
                row.Storage,
            });

        model
            .Entity<Principal>()
            .Navigation(row => row.Detail)
            .IsRequired(required);

        if (filters)
        {
            model
                .Entity<Principal>()
                .HasQueryFilter("principal-visibility", row => row.Visible);

            model
                .Entity<Detail>()
                .HasQueryFilter("dependent-visibility", row => row.Visible);
        }

        if (dependencies)
        {
            model
                .Entity<Rule>()
                .ToTable("SharedRules")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.Id);

            model
                .Entity<Rule>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            model
                .Entity<Rule>()
                .Property(row => row.Partition)
                .HasMaxLength(16);

            model
                .Entity<Rule>()
                .HasQueryFilter(row => row.Visible);

            model
                .Entity<Rule>()
                .HasOne<Detail>()
                .WithMany(row => row.Rules)
                .HasForeignKey(row => new
                {
                    row.Partition,
                    row.Storage,
                });
        }
        else
        {
            model.Ignore<Rule>();
            model
                .Entity<Detail>()
                .Ignore(row => row.Rules);
        }

        foreach (var type in new[] { typeof(Principal), typeof(Detail) })
        {
            foreach (var name in new[]
                {
                    "GraphId",
                    "Id",
                    "From",
                    "To",
                    "Visible",
                    "Enabled",
                })
            {
                model
                    .Entity(type)
                    .Property(name)
                    .HasColumnName(name);
            }
        }

        model.HasGraph<SharedGraph>(graph =>
        {
            graph
                .IsDirected()
                .IsMultigraph();

            graph.Instances<Owner>(source => source
                .HasGraphKey(row => row.Id)
                .HasVersion(row => row.Version)
                .HasIncarnation(row => row.Incarnation));

            graph.Nodes<Node>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            if (principal)
            {
                graph.Edges<Principal>(source => source
                    .HasGraphKey(row => row.GraphId)
                    .HasEdgeKey(row => row.Id)
                    .HasSource(row => row.From)
                    .HasTarget(row => row.To)
                    .WhereSource(row => row.Enabled));
            }
            else
            {
                graph.Edges<Detail>(source =>
                {
                    source
                        .HasGraphKey(row => row.GraphId)
                        .HasEdgeKey(row => row.Id)
                        .HasSource(row => row.From)
                        .HasTarget(row => row.To);

                    if (dependencies)
                    {
                        source.WhereSource(row => row.Enabled && row.Rules.Any(rule => rule.Enabled));
                    }
                    else
                    {
                        source.WhereSource(row => row.Enabled);
                    }
                });
            }

            if (configured)
            {
                graph.HasHostReadProof<long>(
                    "shared-read",
                    proof =>
                    {
                        var owner = proof
                            .FromInstance<Owner>()
                            .Nodes<Node>();

                        if (principal)
                        {
                            owner.Edges<Principal>();
                        }
                        else
                        {
                            owner.Edges<Detail>();
                        }

                        if (dependencies && coverDependency)
                        {
                            owner.Dependency<Rule>(row => row.GraphId);
                        }
                    });
            }

            graph.Adjacency(storage =>
            {
                storage.ToTables("SharedAdj_");

                if (compactOriginals)
                {
                    storage.CompactOriginalReferences();
                }
            });
        });

        model.HasGraph<AliasGraph>(graph =>
        {
            graph
                .IsDirected()
                .IsMultigraph();

            graph.Instances<Owner>(source => source.HasGraphKey(row => row.Id));
            graph.Nodes<Node>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.Edges<Principal>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasEdgeKey(row => row.Id)
                .HasSource(row => row.From)
                .HasTarget(row => row.To)
                .WhereSource(row => row.Enabled));
        });
    }

    private sealed class SourceFault : DbCommandInterceptor
    {
        private readonly CancellationTokenSource _interrupted;
        private readonly string _stage;

        public SourceFault(
            string stage,
            CancellationTokenSource interrupted
        )
        {
            _stage = stage;
            _interrupted = interrupted;
        }

        internal bool Armed { get; set; }
        internal bool Reached { get; private set; }
        internal Exception Failure { get; } = new IOException("The actual shared source stage failed.");

        /// <inheritdoc />
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (Armed
                && _stage is "dispatch"
                && IsSource(command, eventData.CommandSource))
            {
                Reached = true;

                throw Failure;
            }

            return ValueTask.FromResult(result);
        }

        /// <inheritdoc />
        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default
        )
        {
            if (!Armed
                || !IsSource(command, eventData.CommandSource))
            {
                return ValueTask.FromResult(result);
            }

            Reached = true;

            if (_stage is "cancel")
            {
                _interrupted.Cancel();
            }

            return ValueTask.FromResult(
                _stage is "dispose"
                    ? new DisposeFailure(result, Failure)
                    : result);
        }

        private static bool IsSource(
            DbCommand command,
            CommandSource source
        ) => source is CommandSource.LinqQuery
            && command.CommandText.Contains("SharedRows", StringComparison.Ordinal);
    }

    private sealed class SourceBarrier : DbCommandInterceptor
    {
        private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal bool Armed { get; set; }
        internal Task Reached => _reached.Task;
        internal void Release() => _released.TrySetResult();

        /// <inheritdoc />
        public override async ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default
        )
        {
            if (Armed
                && eventData.CommandSource is CommandSource.LinqQuery
                && command.CommandText.Contains("SharedRows", StringComparison.Ordinal))
            {
                _reached.TrySetResult();
                await _released.Task;
            }

            return result;
        }
    }

    private sealed class DisposeFailure : ForwardingDbDataReader
    {
        private readonly Exception _failure;

        public DisposeFailure(
            DbDataReader inner,
            Exception failure
        )
            : base(inner)
        {
            _failure = failure;
        }

        /// <inheritdoc />
        protected override async ValueTask DisposeReaderAsync()
        {
            await Inner.DisposeAsync();

            throw _failure;
        }
    }

    private sealed class PayloadCounter : IDisposable
    {
        private readonly PayloadCounter? _previous = s_payloadReads.Value;

        internal PayloadCounter()
        {
            s_payloadReads.Value = this;
        }

        internal int Calls { get; set; }

        public void Dispose() => s_payloadReads.Value = _previous;
    }

    /// <summary>Provides actual context-valued named filters on the same shared physical model.</summary>
    public sealed class FilteredContext : DbContext
    {
        public FilteredContext(
            DbContextOptions<FilteredContext> options
        )
            : base(options) { }

        /// <summary>Gets or sets the actual context-owned filter operand.</summary>
        public long CurrentGraph { get; init; }

        /// <inheritdoc />
        protected override void OnModelCreating(
            ModelBuilder modelBuilder
        )
        {
            Configure(modelBuilder, false, false, true);
            modelBuilder
                .Entity<Detail>()
                .HasQueryFilter("runtime-domain", row => row.GraphId == CurrentGraph);
        }
    }

    /// <summary>Keeps actual nullable-provider behavior visible in both ordinary and protected model reads.</summary>
    public sealed class NullPayloadConverter : ValueConverter<int?, int>
    {
        public NullPayloadConverter()
            : base(value => value ?? -1, value => Read(value)) { }

        /// <inheritdoc />
        public override bool ConvertsNulls => true;

        /// <summary>Uses the ordinary provider-default input while preserving an injected converter failure.</summary>
        public static int? Read(
            int value
        )
        {
            if (s_payloadReads.Value is { } counter)
            {
                counter.Calls++;
            }

            return s_conversionFailure.Value is { } failure
                ? throw failure
                : value + 17;
        }
    }

    /// <summary>Retains a different legitimate model decoder on the same actual shared native payload column.</summary>
    public sealed class PrincipalPayloadConverter : ValueConverter<int?, int>
    {
        public PrincipalPayloadConverter()
            : base(
                value => value ?? -1,
                value => Read(value)) { }

        /// <inheritdoc />
        public override bool ConvertsNulls => true;

        /// <summary>Records its own use without replacing the dependent property's original decoder.</summary>
        public static int? Read(
            int value
        )
        {
            if (s_payloadReads.Value is { } counter)
            {
                counter.Calls++;
            }

            return value + 117;
        }
    }

    /// <summary>Selects the actual shared root and native maintenance roles.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SharedGraph : GraphAccess<long, int, long>;

    /// <summary>Declares a different actual source over the same native rows.</summary>
    public sealed class AliasGraph : GraphAccess<long, int, long>;

    /// <summary>Owns the declared Host version and incarnation.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Owner : INativeHostEntity
    {
        /// <summary>Records forbidden construction during protected observation.</summary>
        public Owner()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the graph coordinate.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the opaque version.</summary>
        public string Version { get; set; } = string.Empty;

        /// <summary>Gets or sets the nonreused incarnation.</summary>
        public long Incarnation { get; set; }
    }

    /// <summary>Supplies independent structural endpoints.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Node : INativeHostEntity
    {
        /// <summary>Records forbidden construction during protected observation.</summary>
        public Node()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the endpoint identity.</summary>
        public int Id { get; set; }

        /// <summary>Gets or sets the graph coordinate.</summary>
        public long GraphId { get; set; }
    }

    /// <summary>Provides a required principal and genuine aliases for the optional dependent.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Principal : INativeHostEntity
    {
        /// <summary>Records forbidden construction during protected observation.</summary>
        public Principal()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the native collation-sensitive PK coordinate.</summary>
        public string Partition { get; set; } = string.Empty;

        /// <summary>Gets or sets the deliberately lossy decoded PK coordinate.</summary>
        public long Storage { get; set; }

        /// <summary>Gets or sets the graph coordinate.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the injective logical edge key.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the source endpoint.</summary>
        public int From { get; set; }

        /// <summary>Gets or sets the target endpoint.</summary>
        public int To { get; set; }

        /// <summary>Gets or sets the global-filter input.</summary>
        public bool Visible { get; set; }

        /// <summary>Gets or sets the source-filter input.</summary>
        public bool Enabled { get; set; }

        /// <summary>Gets or sets the differently named shared physical payload.</summary>
        public int? Payload { get; set; }

        /// <summary>Gets or sets the real row-sharing navigation.</summary>
        public Detail? Detail { get; set; }
    }

    /// <summary>Consumes implicit required presence columns outside the explicit Graph role set.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Detail : INativeHostEntity
    {
        /// <summary>Records forbidden construction during protected observation.</summary>
        public Detail()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the complete native text PK coordinate.</summary>
        public string Partition { get; set; } = string.Empty;

        /// <summary>Gets or sets the deliberately lossy decoded PK coordinate.</summary>
        public long Storage { get; set; }

        /// <summary>Gets or sets the graph coordinate.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the injective logical edge key.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the source endpoint.</summary>
        public int From { get; set; }

        /// <summary>Gets or sets the target endpoint.</summary>
        public int To { get; set; }

        /// <summary>Gets or sets the global-filter input.</summary>
        public bool Visible { get; set; }

        /// <summary>Gets or sets the source-filter input.</summary>
        public bool Enabled { get; set; }

        /// <summary>Gets or sets one implicit required non-PK presence input.</summary>
        public long Cost { get; set; }

        /// <summary>Gets or sets a required presence input with no Graph role.</summary>
        public int PresenceMarker { get; set; }

        /// <summary>Gets or sets the principal-shared nullable payload.</summary>
        public int? Payload { get; set; }

        /// <summary>Gets the actual independent predicate dependency.</summary>
        public ICollection<Rule> Rules { get; } = new List<Rule>();
    }

    /// <summary>Supplies an independent filtered table in the declared complete protected union.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Rule : INativeHostEntity
    {
        /// <summary>Records forbidden construction during protected observation.</summary>
        public Rule()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the independent physical key.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the protected graph coordinate.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the actual dependent FK text coordinate.</summary>
        public string Partition { get; set; } = string.Empty;

        /// <summary>Gets or sets the actual dependent FK numeric coordinate.</summary>
        public long Storage { get; set; }

        /// <summary>Gets or sets the source-predicate input.</summary>
        public bool Enabled { get; set; }

        /// <summary>Gets or sets the dependency's own global-filter input.</summary>
        public bool Visible { get; set; }
    }
}
