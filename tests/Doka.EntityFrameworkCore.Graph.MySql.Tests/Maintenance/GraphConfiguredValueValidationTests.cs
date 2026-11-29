namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Exercises configured values through public protected native maintenance operations.</summary>
public sealed class GraphConfiguredValueValidationTests
{
    private readonly GraphDatabaseFixture _servers;

    public GraphConfiguredValueValidationTests(
        GraphDatabaseFixture servers
    )
    {
        _servers = servers;
    }

    /// <summary>Pairs real selected servers with independent effective-value and complete-group cases.</summary>
    public static TheoryData<string, string, long, int> Values
    {
        get
        {
            var result = new TheoryData<string, string, long, int>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var scenario in new[]
                    {
                        "ordinary",
                        "cost-zero",
                        "cost-signed",
                        "cost-fallback",
                        "cost-decimal-zero",
                        "cost-decimal-signed",
                        "cost-long-negative",
                        "cost-decimal-negative",
                        "cost-missing",
                        "cost-two-roles",
                        "window-unbounded",
                        "window-absent",
                        "window-owner-scope",
                        "window-converter",
                        "window-converter-reversed",
                        "duration-zero",
                        "duration-negative",
                        "transfer-zero",
                        "transfer-negative",
                        "wait-negative",
                        "mode-valid",
                        "mode-invalid",
                        "profile-gap-outside",
                        "profile-cross-page",
                        "profile-cross-source-conflict",
                        "profile-named-separation",
                        "profile-nonfifo-allowed",
                        "profile-nonfifo-required",
                        "profile-affine-negative-basis",
                        "recurrence-period-valid",
                        "recurrence-period-invalid",
                        "calendar-error-policies-valid",
                        "calendar-pattern-invalid",
                        "rule-local-exceptions",
                    })
                {
                    var invalid = scenario is "cost-long-negative"
                        or "cost-decimal-negative"
                        or "cost-missing"
                        or "cost-two-roles"
                        or "window-converter-reversed"
                        or "window-owner-scope"
                        or "duration-negative"
                        or "wait-negative"
                        or "mode-invalid"
                        or "profile-cross-source-conflict"
                        or "profile-nonfifo-required"
                        or "recurrence-period-invalid"
                        or "calendar-pattern-invalid"
                        or "rule-local-exceptions";

                    result.Add(
                        target.Alias,
                        scenario,
                        true switch
                        {
                            _ when scenario is "transfer-negative" => 2,
                            _ when invalid => 1,
                            _ => 0,
                        },
                        128);
                }

                result.Add(target.Alias, "cost-page-cap", 70, 0);
                result.Add(target.Alias, "cost-page-cap", 70, 2);
            }

            return result;
        }
    }

    /// <summary>Uses independent resource limits rather than elapsed performance thresholds.</summary>
    public static TheoryData<string, string> Budgets
    {
        get
        {
            var result = new TheoryData<string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                result.Add(target.Alias, "work");
                result.Add(target.Alias, "retained");
                result.Add(target.Alias, "elapsed");
            }

            return result;
        }
    }

    /// <summary>Runs one cancellation or injected-fault case for each selected server.</summary>
    public static TheoryData<string> NativeTargets
    {
        get
        {
            var result = new TheoryData<string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                result.Add(target.Alias);
            }

            return result;
        }
    }

    /// <summary>Checks both owner layouts and both allowed undirected endpoint representations.</summary>
    public static TheoryData<string, bool, bool> SimpleOwners
    {
        get
        {
            var result = new TheoryData<string, bool, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                result.Add(target.Alias, false, false);
                result.Add(target.Alias, false, true);
                result.Add(target.Alias, true, false);
                result.Add(target.Alias, true, true);
            }

            return result;
        }
    }

    /// <summary>Qualifies both bounded global scan and root-query chunk consumers.</summary>
    public static TheoryData<string, bool> GlobalAtomicOwners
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

    /// <summary>Qualifies both read roles and the actual named-section association in generated metadata.</summary>
    public static TheoryData<string, bool> CompiledModels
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

    /// <summary>Checks actual effective reads, UTC reconstruction, owner grouping and exact capped counts.</summary>
    [Theory]
    [MemberData(nameof(Values))]
    public async Task ValidateAsync_SelectedValuesAnd_CompleteProfilesFollowTheSharedCoreContract(
        string target,
        string scenario,
        long expected,
        int maximumFindings
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, scenario, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        using var observation = database.Probe.Observe();

        // Act
        var report = await context
            .Graph<ValueGraph>()
            .InGraph(7L)
            .Structural()
            .Maintenance()
            .ValidateAsync(
                new GraphValidationOptions
                {
                    Areas = GraphValidationAreas.ConfiguredValues,
                    MaximumFindings = maximumFindings,
                },
                cancellationToken);

        var commands = database.Probe.Commands.ToArray();

        // Assert
        Assert.Equal(GraphValidationAreas.ConfiguredValues, report.ValidatedAreas);
        Assert.Equal(expected == 0, report.IsValid);
        Assert.Equal(expected, report.TotalFindingCount.Value);
        Assert.Equal(Math.Min(expected, maximumFindings), report.Findings.Count);
        Assert.Equal(expected > maximumFindings, report.FindingsTruncated);
        Assert.All(report.Findings, finding => Assert.Equal(GraphValidationCode.ConfiguredValues, finding.Code));
        Assert.DoesNotContain(
            commands,
            command => command.Sql.StartsWith("INSERT ", StringComparison.Ordinal)
                || command.Sql.StartsWith("UPDATE ", StringComparison.Ordinal)
                || command.Sql.StartsWith("DELETE ", StringComparison.Ordinal));

        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    /// <summary>Actual native owner equality preserves converted atoms and complete reordered simple tuples.</summary>
    [Theory]
    [MemberData(nameof(SimpleOwners))]
    public async Task ValidateAsync_CompleteSimpleOwners_KeepNativeScopeAndUndirectedSymmetry(
        string target,
        bool atomic,
        bool reverse
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            model => ConfigureSimpleOwner(model, atomic),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            context,
            "INSERT INTO `ValueGraphs` (`Id`) VALUES (7), (99)",
            cancellationToken);

        await MaintenanceFixture.ExecuteAsync(
            context,
            """
            INSERT INTO `ValueNodes` (`Id`, `GraphId`, `TransferTicks`, `WaitTicks`)
            VALUES (1, 7, 0, NULL), (2, 7, 0, NULL)
            """,
            cancellationToken);

        await MaintenanceFixture.ExecuteAsync(
            context,
            """INSERT INTO `SimpleValueEdges` (`Id`, `GraphId`, `From`, `To`, `Kind`) VALUES (1, 7, 1, 2, 'U')""",
            cancellationToken);

        var first = reverse
            ? 2
            : 1;

        var second = reverse
            ? 1
            : 2;

        var direction = ((int)EdgeKind.Undirected).ToString(CultureInfo.InvariantCulture);
        var columns = atomic
            ? "`Owner`"
            : "`First`, `Second`, `Direction`";

        var owner = atomic
            ? $$"""'{{first}}|{{second}}|{{direction}}'"""
            : $$"""{{first}}, {{second}}, {{direction}}""";

        await MaintenanceFixture.ExecuteAsync(
            context,
            $$"""
            INSERT INTO `SimpleValueWindows` (`Id`, `GraphId`, {{columns}}, `Start`, `End`)
            VALUES (1, 7, {{owner}}, '2026-01-01 01:00:00', '2026-01-01 03:00:00')
            """,
            cancellationToken);

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        using var observation = database.Probe.Observe();

        // Act
        var report = await context
            .Graph<SimpleValueGraph>()
            .InGraph(7L)
            .Structural()
            .Maintenance()
            .ValidateAsync(
                new GraphValidationOptions
                {
                    Areas = GraphValidationAreas.ConfiguredValues,
                },
                cancellationToken);

        // Assert
        Assert.False(report.IsValid);
        Assert.Equal(1L, report.TotalFindingCount.Value);
        Assert.Equal(GraphValidationAreas.ConfiguredValues, report.ValidatedAreas);
        Assert.IsType<GraphIssueTarget<long, int, SimpleEdgeKey<int>>.Edge>(
            Assert.Single(report.Findings)
                .Target);

        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    /// <summary>An opaque owner is scanned through genuine preacquired parent chunks in both APIs.</summary>
    [Theory]
    [MemberData(nameof(GlobalAtomicOwners))]
    public async Task Open_GlobalAtomicAuxiliaryReads_KeepBoundedActualParentChunks(
        string target,
        bool queryChunks
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateSimpleDatabaseAsync(target, false, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(SimpleValueGraph));
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 2048 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        using var scope = await MySqlGraphWriteProtection.InspectAsync(
            frame,
            binding,
            7L,
            MySqlGraphFeatureSource.RequiredSources(binding.Descriptor),
            null,
            cancellationToken);

        using var features = new MySqlGraphFeatureSource(scope);
        var source = binding.Descriptor.Sources.Single(value => value.Kind is GraphSourceKind.Window);
        using var observation = database.Probe.Observe();

        // Act
        var count = 0;

        using (var current = features.Open(source))
        {
            if (queryChunks)
            {
                while (await current.MoveNextRootAsync(cancellationToken))
                {
                    var query = current.CurrentQuery();
                    var row = Expression.Parameter(query.ElementType, "globalAtomicWindow");
                    var selected = MySqlGraphSourceQuery.Select<bool>(
                        query,
                        Expression.Lambda(Expression.Constant(true), row));

                    using var rows = await MySqlGraphRows<bool>.ReadAsync(
                        selected,
                        execution,
                        2,
                        lease: frame.Lease,
                        cancellationToken: cancellationToken);

                    count += rows?.Count ?? 0;
                }
            }
            else
            {
                while (true)
                {
                    using var page = await current.ReadAsync(2, cancellationToken);

                    if (page is null)
                    {
                        break;
                    }

                    count += page.Count;
                }
            }
        }

        // WHY: Release configured source and feature views before frame completion and zero
        // retained-state/native-reader checks.
        // ReSharper disable once DisposeOnUsingVariable
        features.Dispose();

        // ReSharper disable once DisposeOnUsingVariable
        scope.Dispose();
        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.Equal(1, count);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    /// <summary>A multigraph's named key remains independent even when its CLR type is SimpleEdgeKey.</summary>
    [Theory]
    [MemberData(nameof(NativeTargets))]
    public async Task ValidateAsync_ConvertedSimpleKeyType_DoesNotReplaceAMultigraphNamedIdentity(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateSimpleDatabaseAsync(target, true, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        using var observation = database.Probe.Observe();

        // Act
        var report = await context
            .Graph<NamedSimpleValueGraph>()
            .InGraph(7L)
            .Structural()
            .Maintenance()
            .ValidateAsync(
                new GraphValidationOptions { Areas = GraphValidationAreas.ConfiguredValues },
                cancellationToken);

        // Assert
        Assert.False(report.IsValid);
        Assert.Equal(1L, report.TotalFindingCount.Value);
        var targetIssue = Assert.IsType<GraphIssueTarget<long, int, SimpleEdgeKey<int>>.Edge>(
            Assert.Single(report.Findings)
                .Target);

        Assert.Equal(new SimpleEdgeKey<int>(31, 32, EdgeKind.Directed), targetIssue.Reference.Key);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    /// <summary>No exhausted operation can return a truncated valid report or retain an open reader.</summary>
    [Theory]
    [MemberData(nameof(Budgets))]
    public async Task ValidateAsync_ExhaustedOptionalBudgets_PropagateWithoutASuccessReport(
        string target,
        string budget
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "profile-cross-page", cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var options = budget switch
        {
            "work" => new GraphQueryOptions { MaxExaminedTransitions = 0 },
            "retained" => new GraphQueryOptions { MaxRetainedSearchStates = 16 },
            "elapsed" => new GraphQueryOptions { MaxElapsedTime = TimeSpan.Zero },
            _ => throw new InvalidOperationException("The native budget fixture is unknown."),
        };

        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(() => context
            .Graph<ValueGraph>()
            .InGraph(7L)
            .Structural()
            .WithQueryOptions(options)
            .Maintenance()
            .ValidateAsync(
                new GraphValidationOptions
                {
                    Areas = GraphValidationAreas.ConfiguredValues,
                    MaximumFindings = 0,
                },
                cancellationToken));

        // Assert
        Assert.IsType<GraphBudgetExceededException>(failure);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    /// <summary>Cancellation is an operation failure, independently of finding retention.</summary>
    [Theory]
    [MemberData(nameof(NativeTargets))]
    public async Task ValidateAsync_Cancellation_IsPreservedInsteadOfBecomingAValueFinding(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "cost-page-cap", cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        await canceled.CancelAsync();
        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(() => context
            .Graph<ValueGraph>()
            .InGraph(7L)
            .Structural()
            .Maintenance()
            .ValidateAsync(
                new GraphValidationOptions
                {
                    Areas = GraphValidationAreas.ConfiguredValues,
                    MaximumFindings = 0,
                },
                canceled.Token));

        // Assert
        Assert.IsType<OperationCanceledException>(failure, exactMatch: false);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    /// <summary>A native command fault retains its identity and cannot be translated to configured data.</summary>
    [Theory]
    [MemberData(nameof(NativeTargets))]
    public async Task ValidateAsync_NativeSourceFailure_PreservesTheOriginalExceptionIdentity(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "cost-long-negative", cancellationToken);
        var sentinel = new InvalidOperationException("Configured value native fault sentinel.");
        var interceptor = new FeatureReadFailure(sentinel);
        await using var context = database.CreateContext(interceptor: interceptor);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(() => context
            .Graph<ValueGraph>()
            .InGraph(7L)
            .Structural()
            .Maintenance()
            .ValidateAsync(
                new GraphValidationOptions { Areas = GraphValidationAreas.ConfiguredValues },
                cancellationToken));

        // Assert
        Assert.Same(sentinel, failure);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    /// <summary>Generated runtime metadata preserves effective reads and exact named section groups.</summary>
    [Theory]
    [MemberData(nameof(CompiledModels))]
    public async Task ValidateAsync_CompiledNativeModel_PreservesEffectiveValueValidation(
        string target,
        bool profiles
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(
            target,
            profiles
                ? "profile-named-separation"
                : "cost-long-negative",
            cancellationToken);

        await using var ordinary = database.CreateContext();
        await using var services = GraphWorksetModelTests.DesignServices(ordinary);
        using var compiler = new GraphCompilerDriver();
        var options = new CompiledModelCodeGenerationOptions
        {
            ContextType = typeof(NativeContext),
            ModelNamespace = "Doka.Graph.ConfiguredValues.Generated",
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

        var compilation = await compiler.CompileAsync(
            generated.ToDictionary(file => file.Path, file => file.Code),
            additionalReferences: null,
            assemblyName: null,
            cancellationToken: cancellationToken);

        var generatedType = compilation
            .Load()
            .GetTypes()
            .Single(type => typeof(IModel).IsAssignableFrom(type)
                && type.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static) is not null);

        var model = (IModel)generatedType.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)!
            .GetValue(null)!;

        await using var compiled = database.CreateContext(model: model);
        await using var transaction = await compiled.Database.BeginTransactionAsync(cancellationToken);
        using var observation = database.Probe.Observe();

        // Act
        var report = await compiled
            .Graph<ValueGraph>()
            .InGraph(7L)
            .Structural()
            .Maintenance()
            .ValidateAsync(
                new GraphValidationOptions { Areas = GraphValidationAreas.ConfiguredValues },
                cancellationToken);

        // Assert
        Assert.Equal(profiles, report.IsValid);
        Assert.Equal(
            profiles
                ? 0L
                : 1L,
            report.TotalFindingCount.Value);

        if (!profiles)
        {
            Assert.IsType<GraphIssueTarget<long, int, string>.Edge>(
                Assert.Single(report.Findings)
                    .Target);
        }

        Assert.Equal(GraphValidationAreas.ConfiguredValues, report.ValidatedAreas);
        Assert.Empty(compiled.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    /// <summary>Native complete tuple ownership keeps converted CI atoms, scope and participation together.</summary>
    [Theory]
    [MemberData(nameof(NativeTargets))]
    public async Task ValidateAsync_CompositeConvertedOwner_UsesAllNativeCoordinatesAndTheActualParentFilter(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            ConfigureCompositeOwner,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            context,
            """INSERT INTO `CompositeValueScopes` (`Tenant`, `Graph`) VALUES (11, 7), (99, 7)""",
            cancellationToken);

        await MaintenanceFixture.ExecuteAsync(
            context,
            """
            INSERT INTO `CompositeValueNodes` (`Id`, `Tenant`, `Graph`)
            VALUES (1, 11, 7), (2, 11, 7), (3, 99, 7), (4, 99, 7)
            """,
            cancellationToken);

        await MaintenanceFixture.ExecuteAsync(
            context,
            """
            INSERT INTO `CompositeValueEdges` (`Storage`, `Tenant`, `Graph`, `Class`, `Code`, `From`, `To`,
            `Enabled`)
            VALUES (1, 11, 7, 1, 'EDGE', 1, 2, 1), (2, 11, 7, 2, 'EDGE', 1, 2, 0), (3, 99, 7, 1, 'EDGE', 3,
            4, 1)
            """,
            cancellationToken);

        await MaintenanceFixture.ExecuteAsync(
            context,
            """
            INSERT INTO `CompositeValueWindows` (`Id`, `Tenant`, `Graph`, `Class`, `Code`, `Start`, `End`)
            VALUES (1, 11, 7, 1, 'edge', '2026-01-01 01:00:00', '2026-01-01 03:00:00'), (2, 11, 7, 2,
            'edge', '2026-01-01 01:00:00', '2026-01-01 03:00:00'), (3, 99, 7, 1, 'edge',
            '2026-01-01 01:00:00', '2026-01-01 03:00:00')
            """,
            cancellationToken);

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        using var observation = database.Probe.Observe();

        // Act
        var report = await context
            .Graph<CompositeValueGraph>()
            .InGraph(new ValueScopeKey(11, 7))
            .Structural()
            .Maintenance()
            .ValidateAsync(
                new GraphValidationOptions { Areas = GraphValidationAreas.ConfiguredValues },
                cancellationToken);

        // Assert
        Assert.False(report.IsValid);
        Assert.Equal(1L, report.TotalFindingCount.Value);
        var targetIssue = Assert.IsType<GraphIssueTarget<ValueScopeKey, int, ValueCompositeEdgeKey>.Edge>(
            Assert.Single(report.Findings)
                .Target);

        Assert.Equal(new ValueCompositeEdgeKey(1, new ValueCode("EDGE")), targetIssue.Reference.Key);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    private async Task<NativeDatabase> CreateAsync(
        string target,
        string scenario,
        CancellationToken cancellationToken
    )
    {
        var database = await _servers.CreateDatabaseAsync(
            target,
            model => Configure(model, scenario),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        try
        {
            await using var context = database.CreateContext();
            await context.Database.OpenConnectionAsync(cancellationToken);
            await MaintenanceFixture.ExecuteAsync(
                context,
                "INSERT INTO `ValueGraphs` (`Id`) VALUES (7), (99)",
                cancellationToken);

            await MaintenanceFixture.ExecuteAsync(
                context,
                """
                INSERT INTO `ValueNodes` (`Id`, `GraphId`, `TransferTicks`, `WaitTicks`)
                VALUES (1, 7, 0, NULL), (2, 7, 0, NULL), (3, 99, 0, NULL), (4, 99, 0, NULL)
                """,
                cancellationToken);

            var count = scenario is "cost-page-cap"
                ? 70
                : 1;

            for (var index = 0; index < count; index++)
            {
                var id = (index + 1).ToString(CultureInfo.InvariantCulture);
                var missing = scenario is "cost-missing" or "cost-fallback"
                    ? "NULL"
                    : "1";

                var absent = scenario is "window-absent"
                    ? "0"
                    : "1";

                var start = scenario.StartsWith("window-converter", StringComparison.Ordinal)
                    ? "'2026-01-01 01:00:00'"
                    : "NULL";

                var end = scenario.StartsWith("window-converter", StringComparison.Ordinal)
                    ? "'2026-01-01 03:00:00'"
                    : "NULL";

                await MaintenanceFixture.ExecuteAsync(
                    context,
                    $$"""
                    INSERT INTO `ValueEdges` (`Storage`, `GraphId`, `Id`, `From`, `To`, `Cost`,
                    `DecimalCost`, `WriteCost`, `DurationTicks`, `Start`, `End`, `Present`, `Mode`,
                    `Enabled`)
                    VALUES ({{id}}, 7, 'edge{{id}}', 1, 2, {{missing}}, 1.25, 900, 0, {{start}}, {{end}},
                    {{absent}}, 0, 1)
                    """,
                    cancellationToken);
            }

            var outside = scenario is "window-owner-scope"
                ? "outside"
                : "edge1";

            await MaintenanceFixture.ExecuteAsync(
                context,
                $$"""
                INSERT INTO `ValueEdges` (`Storage`, `GraphId`, `Id`, `From`, `To`, `Cost`, `DecimalCost`,
                `WriteCost`, `DurationTicks`, `Start`, `End`, `Present`, `Mode`, `Enabled`)
                VALUES (900, 99, '{{outside}}', 3, 4, 1, 1.25, 900, 0, NULL, NULL, 1, 0, 1)
                """,
                cancellationToken);

            if (scenario is "window-owner-scope")
            {
                await MaintenanceFixture.ExecuteAsync(
                    context,
                    """
                    INSERT INTO `ValueEdges` (`Storage`, `GraphId`, `Id`, `From`, `To`, `Cost`,
                    `DecimalCost`, `WriteCost`, `DurationTicks`, `Start`, `End`, `Present`, `Mode`,
                    `Enabled`)
                    VALUES (901, 7, 'hidden', 1, 2, 1, 1.25, 900, 0, NULL, NULL, 1, 0, 0)
                    """,
                    cancellationToken);

                await MaintenanceFixture.ExecuteAsync(
                    context,
                    """
                    INSERT INTO `ValueWindows` (`Id`, `GraphId`, `Edge`, `Start`, `End`)
                    VALUES (1, 7, 'EDGE1', '2026-01-01 01:00:00', '2026-01-01 03:00:00'), (2, 99, 'outside',
                    '2026-01-01 01:00:00', '2026-01-01 03:00:00'), (3, 7, 'hidden', '2026-01-01 01:00:00',
                    '2026-01-01 03:00:00')
                    """,
                    cancellationToken);
            }

            if (scenario.StartsWith("profile-", StringComparison.Ordinal))
            {
                await SeedProfileAsync(context, scenario, cancellationToken);
            }

            if (scenario.StartsWith("recurrence-", StringComparison.Ordinal)
                || scenario.StartsWith("calendar-", StringComparison.Ordinal)
                || scenario is "rule-local-exceptions")
            {
                await MaintenanceFixture.ExecuteAsync(
                    context,
                    """
                    INSERT INTO `ValueRules` (`Id`, `GraphId`, `Edge`, `Start`, `End`, `PeriodTicks`,
                    `Interval`)
                    VALUES (1, 7, 'EDGE1', '2026-01-01', '2026-01-02', 864000000000, 1)
                    """,
                    cancellationToken);

                if (scenario is "rule-local-exceptions")
                {
                    await MaintenanceFixture.ExecuteAsync(
                        context,
                        """
                        INSERT INTO `ValueRules` (`Id`, `GraphId`, `Edge`, `Start`, `End`, `PeriodTicks`,
                        `Interval`)
                        VALUES (2, 7, 'edge1', '2026-01-01', '2026-01-02', 864000000000, 1)
                        """,
                        cancellationToken);

                    await MaintenanceFixture.ExecuteAsync(
                        context,
                        """
                        INSERT INTO `ValueExceptions` (`Id`, `GraphId`, `Rule`, `Start`, `End`)
                        VALUES (1, 7, 1, '2026-01-01', '2026-01-02')
                        """,
                        cancellationToken);
                }
            }

            return database;
        }
        catch
        {
            await database.DisposeAsync();

            throw;
        }
    }

    private async Task<NativeDatabase> CreateSimpleDatabaseAsync(
        string target,
        bool named,
        CancellationToken cancellationToken
    )
    {
        var database = await _servers.CreateDatabaseAsync(
            target,
            model => ConfigureSimpleOwner(model, true, named),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        try
        {
            await using var context = database.CreateContext();
            await context.Database.OpenConnectionAsync(cancellationToken);
            await MaintenanceFixture.ExecuteAsync(
                context,
                "INSERT INTO `ValueGraphs` (`Id`) VALUES (7)",
                cancellationToken);

            await MaintenanceFixture.ExecuteAsync(
                context,
                """
                INSERT INTO `ValueNodes` (`Id`, `GraphId`, `TransferTicks`, `WaitTicks`)
                VALUES (1, 7, 0, NULL), (2, 7, 0, NULL)
                """,
                cancellationToken);

            var namedColumn = named
                ? ", `NamedKey`"
                : string.Empty;

            var namedValue = named
                ? ", '31|32|0'"
                : string.Empty;

            await MaintenanceFixture.ExecuteAsync(
                context,
                $$"""
                INSERT INTO `SimpleValueEdges` (`Id`, `GraphId`, `From`, `To`, `Kind`{{namedColumn}})
                VALUES (1, 7, 1, 2, 'U'{{namedValue}})
                """,
                cancellationToken);

            var owner = named
                ? "31|32|0"
                : "2|1|1";

            await MaintenanceFixture.ExecuteAsync(
                context,
                $$"""
                INSERT INTO `SimpleValueWindows` (`Id`, `GraphId`, `Owner`, `Start`, `End`)
                VALUES (1, 7, '{{owner}}', '2026-01-01 01:00:00', '2026-01-01 03:00:00')
                """,
                cancellationToken);

            return database;
        }
        catch
        {
            await database.DisposeAsync();

            throw;
        }
    }

    private static async Task SeedProfileAsync(
        NativeContext context,
        string scenario,
        CancellationToken cancellationToken
    )
    {
        await MaintenanceFixture.ExecuteAsync(
            context,
            """
            INSERT INTO `ValueWindows` (`Id`, `GraphId`, `Edge`, `Start`, `End`)
            VALUES (1, 7, 'EDGE1', '2026-01-01', '2026-01-02')
            """,
            cancellationToken);

        await MaintenanceFixture.ExecuteAsync(
            context,
            """
            INSERT INTO `ValueOtherSections` (`Id`, `GraphId`, `Edge`, `Start`, `End`, `Kind`, `Duration`,
            `Origin`, `Change`, `Elapsed`)
            VALUES (900, 99, 'EDGE1', '2026-01-01', '2026-01-02', 0, '00:00:03', '2025-12-31', 0, 1)
            """,
            cancellationToken);

        if (scenario is "profile-cross-page")
        {
            for (var index = 0; index < 70; index++)
            {
                await InsertSectionAsync(
                    context,
                    "ValueSections",
                    index + 1,
                    "'2026-01-01'",
                    "'2026-01-02'",
                    "'00:00:00'",
                    0,
                    0,
                    1,
                    cancellationToken);
            }

            return;
        }

        if (scenario is "profile-affine-negative-basis")
        {
            await InsertSectionAsync(
                context,
                "ValueSections",
                1,
                "'2026-01-01'",
                "'2026-01-02'",
                "'-00:00:01'",
                1,
                1,
                1,
                cancellationToken);

            return;
        }

        if (scenario.StartsWith("profile-nonfifo", StringComparison.Ordinal))
        {
            await InsertSectionAsync(
                context,
                "ValueSections",
                1,
                "'2026-01-01'",
                "'2026-01-01 12:00:00'",
                "'02:00:00'",
                0,
                0,
                1,
                cancellationToken);

            await InsertSectionAsync(
                context,
                "ValueSections",
                2,
                "'2026-01-01 12:00:00'",
                "'2026-01-02'",
                "'00:00:00'",
                0,
                0,
                1,
                cancellationToken);

            return;
        }

        await InsertSectionAsync(
            context,
            "ValueSections",
            1,
            "'2026-01-01'",
            "'2026-01-02'",
            "'00:00:00'",
            0,
            0,
            1,
            cancellationToken);

        if (scenario is "profile-cross-source-conflict" or "profile-named-separation")
        {
            await InsertSectionAsync(
                context,
                "ValueOtherSections",
                1,
                "'2026-01-01'",
                "'2026-01-02'",
                "'00:00:01'",
                0,
                0,
                1,
                cancellationToken);
        }
    }

    private static Task InsertSectionAsync(
        NativeContext context,
        string table,
        int id,
        string start,
        string end,
        string duration,
        int kind,
        long change,
        long elapsed,
        CancellationToken cancellationToken
    ) => MaintenanceFixture.ExecuteAsync(
        context,
        $$"""
        INSERT INTO `{{table}}` (`Id`, `GraphId`, `Edge`, `Start`, `End`, `Kind`, `Duration`, `Origin`,
        `Change`, `Elapsed`)
        VALUES ({{id.ToString(CultureInfo.InvariantCulture)}}, 7, 'EDGE1', {{start}}, {{end}},
        {{kind.ToString(CultureInfo.InvariantCulture)}}, {{duration}}, '2025-12-31',
        {{change.ToString(CultureInfo.InvariantCulture)}},
        {{elapsed.ToString(CultureInfo.InvariantCulture)}})
        """,
        cancellationToken);

    private static void Configure(
        ModelBuilder model,
        string scenario
    )
    {
        model
            .HasCharSet("utf8mb4")
            .UseCollation("utf8mb4_unicode_ci");

        model
            .Entity<ValueInstance>()
            .ToTable("ValueGraphs")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<ValueInstance>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<ValueNode>()
            .ToTable("ValueNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<ValueNode>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<ValueEdge>()
            .ToTable("ValueEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Storage);

        model
            .Entity<ValueEdge>()
            .Property(row => row.Storage)
            .ValueGeneratedNever();

        model
            .Entity<ValueEdge>()
            .Property(row => row.Id)
            .HasMaxLength(96)
            .IsRequired();

        model
            .Entity<ValueEdge>()
            .Property(row => row.DecimalCost)
            .HasPrecision(20, 5);

        if (scenario is "window-owner-scope")
        {
            model
                .Entity<ValueEdge>()
                .HasAlternateKey(row => row.Id);

            ConfigureWindow<ValueWindow>(model, "ValueWindows");
            model
                .Entity<ValueWindow>()
                .Property(row => row.End)
                .HasConversion(
                    new ValueConverter<DateTime, DateTime>(value => value.AddHours(4), value => value.AddHours(-4)));
        }

        if (scenario is "mode-invalid")
        {
            model
                .Entity<ValueEdge>()
                .Property(row => row.Mode)
                .HasConversion(
                    new ValueConverter<GraphEdgeAvailabilityRule, int>(
                        value => (int)value,
                        value => (GraphEdgeAvailabilityRule)(value - 1)));
        }

        if (scenario.StartsWith("window-converter", StringComparison.Ordinal))
        {
            var shift = scenario is "window-converter-reversed"
                ? 4
                : 1;

            model
                .Entity<ValueEdge>()
                .Property(row => row.End)
                .HasConversion(
                    new ValueConverter<DateTime, DateTime>(
                        value => value.AddHours(shift),
                        value => value.AddHours(-shift)));
        }

        if (scenario.StartsWith("profile-", StringComparison.Ordinal)
            || scenario is "rule-local-exceptions")
        {
            ConfigureWindow<ValueWindow>(model, "ValueWindows");
            ConfigureSection<ValueSection>(model, "ValueSections");
            ConfigureSection<ValueOtherSection>(model, "ValueOtherSections");
        }

        if (scenario.StartsWith("recurrence-", StringComparison.Ordinal)
            || scenario.StartsWith("calendar-", StringComparison.Ordinal)
            || scenario is "rule-local-exceptions")
        {
            model
                .Entity<ValueRule>()
                .HasBaseType((Type?)null)
                .ToTable("ValueRules")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.Id);

            model
                .Entity<ValueRule>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            model
                .Entity<ValueRule>()
                .Property(row => row.Edge)
                .HasMaxLength(96)
                .IsRequired();

            model
                .Entity<ValueRule>()
                .Ignore(row => row.Rule);

            ConfigureWindow<ValueExclusion>(model, "ValueExceptions");
        }

        model.HasGraph<ValueGraph>(graph =>
        {
            graph
                .IsDirected()
                .IsMultigraph();

            graph.Instances<ValueInstance>(source => source.HasGraphKey(row => row.Id));
            graph.Nodes<ValueNode>(source =>
            {
                source
                    .HasGraphKey(row => row.GraphId)
                    .HasNodeKey(row => row.Id);

                if (scenario is "transfer-zero" or "transfer-negative")
                {
                    source.TransferRules(
                        row => TimeSpan.FromTicks(
                            row.TransferTicks
                            - (scenario == "transfer-negative"
                                ? 1
                                : 0)),
                        row => null);
                }

                if (scenario is "wait-negative")
                {
                    source.TransferRules(
                        row => TimeSpan.Zero,
                        row => row.Id == 1
                            ? TimeSpan.FromTicks(-1)
                            : null);
                }
            });

            graph.Edges<ValueEdge>(source =>
            {
                source
                    .HasGraphKey(row => row.GraphId)
                    .HasEdgeKey(row => row.Id)
                    .HasSource(row => row.From)
                    .HasTarget(row => row.To)
                    .WhereSource(row => row.Enabled);

                if (scenario.StartsWith("cost-", StringComparison.Ordinal))
                {
                    Costs(source, scenario);
                }

                if (scenario.StartsWith("window-", StringComparison.Ordinal)
                    && scenario is not "window-owner-scope")
                {
                    source.Validity(validity => validity
                        .SingleInterval(row => row.Start, row => row.End)
                        .HasPresence(row => row.Present));
                }

                if (scenario is "window-owner-scope")
                {
                    source.Validity(validity => validity
                        .MultipleIntervals()
                        .Intervals<ValueWindow>(window =>
                            window
                                .HasEdgeKey(row => row.Edge)
                                .HasWindow(row => row.Start, row => row.End)));
                }

                if (scenario.StartsWith("duration-", StringComparison.Ordinal))
                {
                    source.Durations(
                        new GraphDurations("duration"),
                        duration => duration.Read(row =>
                            TimeSpan.FromTicks(
                                row.DurationTicks
                                - (scenario == "duration-negative"
                                    ? 1
                                    : 0))));

                    source.Durations(new GraphDurations("shared-zero"), duration => duration.Constant(TimeSpan.Zero));
                }

                if (scenario is "mode-valid" or "mode-invalid")
                {
                    source.JourneyAvailabilityRule(row => row.Mode);
                }

                if (scenario.StartsWith("profile-", StringComparison.Ordinal))
                {
                    source.Validity(validity => validity
                        .MultipleIntervals()
                        .Intervals<ValueWindow>(window =>
                            window
                                .HasGraphKey(row => row.GraphId)
                                .HasEdgeKey(row => row.Edge)
                                .HasWindow(row => row.Start, row => row.End)));

                    source.Durations(
                        new GraphDurations("profile"),
                        duration =>
                        {
                            duration.Segments<ValueSection>(Section);

                            if (scenario is not "profile-named-separation")
                            {
                                duration.Segments<ValueOtherSection>(Section);
                            }

                            if (scenario is "profile-nonfifo-required")
                            {
                                duration.RequireFifo();
                            }
                        });

                    if (scenario is "profile-named-separation")
                    {
                        source.Durations(
                            new GraphDurations("profile:other"),
                            duration =>
                                duration.Segments<ValueOtherSection>(Section));
                    }
                }

                if (scenario.StartsWith("recurrence-", StringComparison.Ordinal)
                    || scenario.StartsWith("calendar-", StringComparison.Ordinal)
                    || scenario is "rule-local-exceptions")
                {
                    source.Validity(validity => validity
                        .MultipleIntervals()
                        .Recurring<ValueRule>(rule =>
                        {
                            rule
                                .HasGraphKey(row => row.GraphId)
                                .HasEdgeKey(row => row.Edge)
                                .HasRuleKey(row => row.Id);

                            if (scenario.StartsWith("calendar-", StringComparison.Ordinal))
                            {
                                rule.Read(row => new GraphRecurrence.Calendar(
                                    new GraphCalendarPattern.Daily(
                                        row.Interval
                                        - (scenario == "calendar-pattern-invalid"
                                            ? 2
                                            : 0)),
                                    "UTC",
                                    row.Start!.Value,
                                    new GraphCalendarWindow.StartWithDuration(TimeSpan.Zero, TimeSpan.FromHours(1)),
                                    new GraphClockResolution(GraphClockGap.Error, GraphClockFold.Error),
                                    GraphGeneratedWindowPolicy.Error,
                                    default));
                            }
                            else
                            {
                                rule.Read(row => new GraphRecurrence.UtcPeriodic(
                                    new GraphTimeWindow(row.Start, row.End),
                                    TimeSpan.FromTicks(
                                        row.PeriodTicks
                                        - (scenario == "recurrence-period-invalid"
                                            ? 864000000001L
                                            : 0)),
                                    new GraphRecurrenceBounds(1, null, null)));
                            }

                            rule.Exceptions<ValueExclusion>(window => window
                                .HasGraphKey(row => row.GraphId)
                                .HasRuleKey(row => row.Rule)
                                .HasWindow(row => row.Start, row => row.End));
                        }));

                    if (scenario is "rule-local-exceptions")
                    {
                        source.Durations(
                            new GraphDurations("empty-profile"),
                            duration =>
                                duration.Segments<ValueSection>(Section));
                    }
                }
            });

            if (scenario.StartsWith("window-converter", StringComparison.Ordinal))
            {
                // WHY: Stored UTC must bypass this input-only callback; reapplication changes the interval.
                graph.Time(time => time.UseInputConverter(static _ =>
                    throw new InvalidOperationException("Stored UTC was interpreted as external input.")));
            }
        });
    }

    private static void ConfigureSimpleOwner(
        ModelBuilder model,
        bool atomic,
        bool named = false
    )
    {
        model
            .HasCharSet("utf8mb4")
            .UseCollation("utf8mb4_unicode_ci");

        model
            .Entity<ValueInstance>()
            .ToTable("ValueGraphs")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<ValueInstance>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<ValueNode>()
            .ToTable("ValueNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<ValueNode>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<SimpleValueEdge>()
            .ToTable("SimpleValueEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<SimpleValueEdge>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<SimpleValueEdge>()
            .Property(row => row.Kind)
            .HasMaxLength(1)
            .IsRequired();

        if (named)
        {
            model
                .Entity<SimpleValueEdge>()
                .Property(row => row.NamedKey)
                .HasMaxLength(96)
                .HasConversion(
                    new ValueConverter<SimpleEdgeKey<int>, string>(
                        value => EncodeSimple(value),
                        value => DecodeSimple(value)));
        }
        else
        {
            model
                .Entity<SimpleValueEdge>()
                .Ignore(row => row.NamedKey);
        }

        model
            .Entity<SimpleValueWindow>()
            .ToTable("SimpleValueWindows")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<SimpleValueWindow>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<SimpleValueWindow>()
            .Property(row => row.End)
            .HasConversion(
                new ValueConverter<DateTime, DateTime>(value => value.AddHours(4), value => value.AddHours(-4)));

        if (atomic)
        {
            model
                .Entity<SimpleValueWindow>()
                .Ignore(row => row.First)
                .Ignore(row => row.Second)
                .Ignore(row => row.Direction);

            model
                .Entity<SimpleValueWindow>()
                .Property(row => row.Owner)
                .HasMaxLength(96)
                .HasConversion(
                    new ValueConverter<SimpleEdgeKey<int>, string>(
                        value => EncodeSimple(value),
                        value => DecodeSimple(value)));
        }
        else
        {
            model
                .Entity<SimpleValueWindow>()
                .Ignore(row => row.Owner);
        }

        var shape = GraphKey.Components(
            (SimpleEdgeKey<int> key) => new
            {
                Target = key.Second,
                Mode = key.Kind,
                Origin = key.First,
            },
            parts => new SimpleEdgeKey<int>(parts.Origin, parts.Target, parts.Mode));

        if (named)
        {
            model.HasGraph<NamedSimpleValueGraph>(ConfigureGraph);
        }
        else
        {
            model.HasGraph<SimpleValueGraph>(ConfigureGraph);
        }

        void ConfigureGraph<TGraph>(
            GraphModelBuilder<TGraph> graph
        )
            where TGraph : GraphAccess
        {
            graph.IsMixed();

            if (named)
            {
                graph.IsMultigraph();
            }

            graph.Instances<ValueInstance>(source => source.HasGraphKey(row => row.Id));
            graph.Nodes<ValueNode>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.Edges<SimpleValueEdge>(source =>
            {
                source
                    .HasGraphKey(row => row.GraphId)
                    .HasSource(row => row.From)
                    .HasTarget(row => row.To)
                    .HasKind(row => row.Kind, "D", "U");

                if (named)
                {
                    source.HasEdgeKey(row => row.NamedKey);
                }

                source.Validity(validity => validity
                    .MultipleIntervals()
                    .Intervals<SimpleValueWindow>(window =>
                    {
                        window
                            .HasGraphKey(row => row.GraphId)
                            .HasWindow(row => row.Start, row => row.End);

                        if (atomic)
                        {
                            window.HasEdgeKey(row => row.Owner);
                        }
                        else
                        {
                            window.HasEdgeKey(
                                shape,
                                row => new
                                {
                                    Target = row.Second,
                                    Mode = row.Direction,
                                    Origin = row.First,
                                });
                        }
                    }));
            });
        }
    }

    private static void ConfigureCompositeOwner(
        ModelBuilder model
    )
    {
        model
            .HasCharSet("utf8mb4")
            .UseCollation("utf8mb4_unicode_ci");

        model
            .Entity<CompositeValueInstance>()
            .ToTable("CompositeValueScopes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.Tenant,
                row.Graph,
            });

        model
            .Entity<CompositeValueNode>()
            .ToTable("CompositeValueNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<CompositeValueNode>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<CompositeValueEdge>()
            .ToTable("CompositeValueEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Storage);

        model
            .Entity<CompositeValueEdge>()
            .Property(row => row.Storage)
            .ValueGeneratedNever();

        model
            .Entity<CompositeValueWindow>()
            .ToTable("CompositeValueWindows")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<CompositeValueWindow>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        var converter = new ValueConverter<ValueCode, string>(value => value.Value, value => new ValueCode(value));
        model
            .Entity<CompositeValueEdge>()
            .Property(row => row.Code)
            .HasConversion(converter)
            .HasMaxLength(96);

        model
            .Entity<CompositeValueWindow>()
            .Property(row => row.Code)
            .HasConversion(converter)
            .HasMaxLength(96);

        model
            .Entity<CompositeValueWindow>()
            .Property(row => row.End)
            .HasConversion(
                new ValueConverter<DateTime, DateTime>(value => value.AddHours(4), value => value.AddHours(-4)));

        var scope = GraphKey.Components(
            (ValueScopeKey key) => new
            {
                key.Tenant,
                key.Graph,
            },
            parts => new ValueScopeKey(parts.Tenant, parts.Graph));

        var owner = GraphKey.Components(
            (ValueCompositeEdgeKey key) => new
            {
                key.Class,
                key.Code,
            },
            parts => new ValueCompositeEdgeKey(parts.Class, parts.Code));

        model.HasGraph<CompositeValueGraph>(graph =>
        {
            graph
                .IsDirected()
                .IsMultigraph();

            graph.Instances<CompositeValueInstance>(source => source.HasGraphKey(
                scope,
                row => new
                {
                    row.Tenant,
                    row.Graph,
                }));

            graph.Nodes<CompositeValueNode>(source => source
                .HasGraphKey(
                    scope,
                    row => new
                    {
                        row.Tenant,
                        row.Graph,
                    })
                .HasNodeKey(row => row.Id));

            graph.Edges<CompositeValueEdge>(source => source
                .HasGraphKey(
                    scope,
                    row => new
                    {
                        row.Tenant,
                        row.Graph,
                    })
                .HasEdgeKey(
                    owner,
                    row => new
                    {
                        row.Class,
                        row.Code,
                    })
                .HasSource(row => row.From)
                .HasTarget(row => row.To)
                .WhereSource(row => row.Enabled)
                .Validity(validity => validity
                    .MultipleIntervals()
                    .Intervals<CompositeValueWindow>(window => window
                        .HasGraphKey(
                            scope,
                            row => new
                            {
                                row.Tenant,
                                row.Graph,
                            })
                        .HasEdgeKey(
                            owner,
                            row => new
                            {
                                row.Class,
                                row.Code,
                            })
                        .HasWindow(row => row.Start, row => row.End))));
        });
    }

    private static string EncodeSimple(
        SimpleEdgeKey<int> key
    ) => key.First.ToString(CultureInfo.InvariantCulture)
        + "|"
        + key.Second.ToString(CultureInfo.InvariantCulture)
        + "|"
        + ((int)key.Kind).ToString(CultureInfo.InvariantCulture);

    private static SimpleEdgeKey<int> DecodeSimple(
        string value
    )
    {
        var parts = value.Split('|');

        return new SimpleEdgeKey<int>(
            int.Parse(parts[0], CultureInfo.InvariantCulture),
            int.Parse(parts[1], CultureInfo.InvariantCulture),
            (EdgeKind)int.Parse(parts[2], CultureInfo.InvariantCulture));
    }

    private static void Costs(
        EdgeBuilder<ValueEdge> edge,
        string scenario
    )
    {
        if (scenario is "cost-signed")
        {
            edge.Costs(GraphCosts.SignedInt64("signed"), cost => cost.Read(row => -(row.Cost ?? 0)));

            return;
        }

        if (scenario is "cost-decimal-negative")
        {
            edge.Costs(GraphCosts.Decimal("decimal"), cost => cost.Read(row => -row.DecimalCost!.Value));

            return;
        }

        if (scenario is "cost-decimal-zero")
        {
            edge.Costs(GraphCosts.Decimal("decimal-zero"), cost => cost.Read(row => row.DecimalCost!.Value - 1.25m));

            return;
        }

        if (scenario is "cost-decimal-signed")
        {
            edge.Costs(GraphCosts.SignedDecimal("decimal-signed"), cost => cost.Read(row => -row.DecimalCost!.Value));

            return;
        }

        if (scenario is "cost-long-negative" or "cost-page-cap")
        {
            edge.Costs(
                GraphCosts.Int64("actual-read"),
                cost => cost
                    .Read(row => -row.Cost!.Value)
                    .WriteTo(row => row.WriteCost));

            return;
        }

        if (scenario is "cost-missing")
        {
            edge.Costs(GraphCosts.Int64("missing"), cost => cost.Read(row => row.Cost!.Value));

            return;
        }

        edge.Costs(
            GraphCosts.Int64("first"),
            cost => cost.Read(row => scenario == "cost-zero"
                ? 0
                : row.Cost ?? 0));

        if (scenario is "cost-two-roles")
        {
            edge.Costs(GraphCosts.Int64("second"), cost => cost.Read(row => -row.Cost!.Value));
        }
    }

    private static void ConfigureWindow<T>(
        ModelBuilder model,
        string table
    )
        where T : ValueWindow
    {
        model
            .Entity<T>()
            .HasBaseType((Type?)null)
            .ToTable(table)
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<T>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        if (typeof(T) == typeof(ValueExclusion))
        {
            model
                .Entity<T>()
                .Ignore(row => row.Edge);
        }
        else
        {
            model
                .Entity<T>()
                .Property(row => row.Edge)
                .HasMaxLength(96)
                .IsRequired();

            model
                .Entity<T>()
                .Ignore(row => row.Rule);
        }
    }

    private static void ConfigureSection<T>(
        ModelBuilder model,
        string table
    )
        where T : ValueSection
    {
        model
            .Entity<T>()
            .HasBaseType((Type?)null)
            .ToTable(table)
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<T>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<T>()
            .Property(row => row.Edge)
            .HasMaxLength(96)
            .IsRequired();

        model
            .Entity<T>()
            .Ignore(row => row.Rule);
    }

    private static void Section<T>(
        GraphDurationRowBuilder<T> section
    )
        where T : ValueSection => section
        .HasGraphKey(row => row.GraphId)
        .HasEdgeKey(row => row.Edge)
        .HasWindow(row => row.Start, row => row.End)
        .HasKind(row => row.Kind)
        .HasBaseDuration(row => row.Duration)
        .HasLinearOrigin(row => row.Origin)
        .HasLinearRate(row => row.Change, row => row.Elapsed);

    /// <summary>Uses native scoped independent original identities for configured value inspection.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ValueGraph : GraphAccess<long, int, string>;

    /// <summary>Uses complete structural identities in a mixed graph.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SimpleValueGraph : GraphAccess<long, int>;

    /// <summary>Uses the Core simple-key value as an independent named multigraph identity.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class NamedSimpleValueGraph : GraphAccess<long, int, SimpleEdgeKey<int>>;

    /// <summary>Uses complete composite graph and converted original owner identities.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CompositeValueGraph : GraphAccess<ValueScopeKey, int, ValueCompositeEdgeKey>;

    /// <summary>Identifies a graph by both native coordinates.</summary>
    /// <param name="Tenant">The native tenant coordinate.</param>
    /// <param name="Graph">The native graph coordinate.</param>
    public readonly record struct ValueScopeKey(
        int Tenant,
        int Graph
    );

    /// <summary>Preserves a converted model atom independently of native CI equality.</summary>
    /// <param name="Value">The actual spelling retained by the model.</param>
    public readonly record struct ValueCode(string Value);

    /// <summary>Identifies an original by both native owner coordinates.</summary>
    /// <param name="Class">The native owner class.</param>
    /// <param name="Code">The converted CI owner atom.</param>
    public readonly record struct ValueCompositeEdgeKey(
        int Class,
        ValueCode Code
    );

    /// <summary>Supplies actual composite graph population storage.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CompositeValueInstance : INativeHostEntity
    {
        /// <summary>Records forbidden entity construction during observation.</summary>
        public CompositeValueInstance()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the tenant coordinate.</summary>
        public int Tenant { get; set; }

        /// <summary>Gets or sets the graph coordinate.</summary>
        public int Graph { get; set; }
    }

    /// <summary>Supplies nodes in a complete composite scope.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CompositeValueNode : INativeHostEntity
    {
        /// <summary>Records forbidden entity construction during observation.</summary>
        public CompositeValueNode()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the physical and canonical node identity.</summary>
        public int Id { get; set; }

        /// <summary>Gets or sets the tenant coordinate.</summary>
        public int Tenant { get; set; }

        /// <summary>Gets or sets the graph coordinate.</summary>
        public int Graph { get; set; }
    }

    /// <summary>Supplies a complete converted original owner and source participation.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CompositeValueEdge : INativeHostEntity
    {
        /// <summary>Records forbidden entity construction during observation.</summary>
        public CompositeValueEdge()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the complete physical locator.</summary>
        public int Storage { get; set; }

        /// <summary>Gets or sets the tenant coordinate.</summary>
        public int Tenant { get; set; }

        /// <summary>Gets or sets the graph coordinate.</summary>
        public int Graph { get; set; }

        /// <summary>Gets or sets the first canonical owner coordinate.</summary>
        public int Class { get; set; }

        /// <summary>Gets or sets the converted canonical owner coordinate.</summary>
        public ValueCode Code { get; set; }

        /// <summary>Gets or sets the source endpoint.</summary>
        public int From { get; set; }

        /// <summary>Gets or sets the target endpoint.</summary>
        public int To { get; set; }

        /// <summary>Gets or sets native parent participation.</summary>
        public bool Enabled { get; set; }
    }

    /// <summary>Supplies an auxiliary complete owner tuple with logical converter-observable bad bounds.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CompositeValueWindow : INativeHostEntity
    {
        /// <summary>Records forbidden entity construction during observation.</summary>
        public CompositeValueWindow()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the complete physical locator.</summary>
        public int Id { get; set; }

        /// <summary>Gets or sets the tenant coordinate.</summary>
        public int Tenant { get; set; }

        /// <summary>Gets or sets the graph coordinate.</summary>
        public int Graph { get; set; }

        /// <summary>Gets or sets the first native owner coordinate.</summary>
        public int Class { get; set; }

        /// <summary>Gets or sets the converted native owner coordinate.</summary>
        public ValueCode Code { get; set; }

        /// <summary>Gets or sets the stored inclusive boundary.</summary>
        public DateTime? Start { get; set; }

        /// <summary>Gets or sets the converted exclusive boundary.</summary>
        public DateTime? End { get; set; }
    }

    /// <summary>Supplies the structural native owner of a simple auxiliary row.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SimpleValueEdge : INativeHostEntity
    {
        /// <summary>Records forbidden entity construction during observation.</summary>
        public SimpleValueEdge()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the physical locator.</summary>
        public int Id { get; set; }

        /// <summary>Gets or sets the actual graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the source endpoint.</summary>
        public int From { get; set; }

        /// <summary>Gets or sets the target endpoint.</summary>
        public int To { get; set; }

        /// <summary>Gets or sets the declared native discriminator.</summary>
        public string Kind { get; set; } = string.Empty;

        /// <summary>Gets or sets the independent named key, unrelated to the actual edge endpoints.</summary>
        public SimpleEdgeKey<int> NamedKey { get; set; }
    }

    /// <summary>Supplies atomic or complete tuple owner storage with converter-observable invalid bounds.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SimpleValueWindow : INativeHostEntity
    {
        /// <summary>Records forbidden entity construction during observation.</summary>
        public SimpleValueWindow()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the physical locator.</summary>
        public int Id { get; set; }

        /// <summary>Gets or sets the actual graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the opaque converted complete owner.</summary>
        public SimpleEdgeKey<int> Owner { get; set; }

        /// <summary>Gets or sets the first explicit native endpoint.</summary>
        public int First { get; set; }

        /// <summary>Gets or sets the second explicit native endpoint.</summary>
        public int Second { get; set; }

        /// <summary>Gets or sets the explicit structural kind coordinate.</summary>
        public EdgeKind Direction { get; set; }

        /// <summary>Gets or sets the stored inclusive boundary.</summary>
        public DateTime? Start { get; set; }

        /// <summary>Gets or sets the converted exclusive boundary.</summary>
        public DateTime? End { get; set; }
    }

    /// <summary>Supplies actual graph-instance storage.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ValueInstance : INativeHostEntity
    {
        /// <summary>Records forbidden entity construction during observation.</summary>
        public ValueInstance()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the instance key.</summary>
        public long Id { get; set; }
    }

    /// <summary>Supplies structural nodes and independent journey read inputs.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ValueNode : INativeHostEntity
    {
        /// <summary>Records forbidden entity construction during observation.</summary>
        public ValueNode()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the physical and canonical key.</summary>
        public int Id { get; set; }

        /// <summary>Gets or sets the graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the scalar read input.</summary>
        public long TransferTicks { get; set; }

        /// <summary>Gets or sets the optional scalar read input.</summary>
        public long? WaitTicks { get; set; }
    }

    /// <summary>Supplies actual selected scalar values without entity materialization.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ValueEdge : INativeHostEntity
    {
        /// <summary>Records forbidden entity construction during observation.</summary>
        public ValueEdge()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the physical locator.</summary>
        public long Storage { get; set; }

        /// <summary>Gets or sets the graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the native case-insensitive original identity.</summary>
        public string Id { get; set; } = string.Empty;

        /// <summary>Gets or sets the source endpoint.</summary>
        public int From { get; set; }

        /// <summary>Gets or sets the target endpoint.</summary>
        public int To { get; set; }

        /// <summary>Gets or sets the nullable effective cost input.</summary>
        public long? Cost { get; set; }

        /// <summary>Gets or sets the exact decimal input.</summary>
        public decimal? DecimalCost { get; set; }

        /// <summary>Gets or sets the distinct writable cost destination.</summary>
        public long WriteCost { get; set; }

        /// <summary>Gets or sets the direct duration read input.</summary>
        public long DurationTicks { get; set; }

        /// <summary>Gets or sets the stored inclusive bound.</summary>
        public DateTime? Start { get; set; }

        /// <summary>Gets or sets the stored exclusive bound.</summary>
        public DateTime? End { get; set; }

        /// <summary>Gets or sets explicit interval presence.</summary>
        public bool Present { get; set; }

        /// <summary>Gets or sets the explicitly selected traversal rule.</summary>
        public GraphEdgeAvailabilityRule Mode { get; set; }

        /// <summary>Gets or sets declared source participation.</summary>
        public bool Enabled { get; set; }
    }

    /// <summary>Supplies narrow auxiliary windows with a native scoped owner.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public class ValueWindow : INativeHostEntity
    {
        /// <summary>Records forbidden entity construction during observation.</summary>
        public ValueWindow()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the physical locator.</summary>
        public int Id { get; set; }

        /// <summary>Gets or sets the graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the actual original owner spelling.</summary>
        public string Edge { get; set; } = string.Empty;

        /// <summary>Gets or sets a rule-local owner.</summary>
        public int Rule { get; set; }

        /// <summary>Gets or sets the stored inclusive bound.</summary>
        public DateTime? Start { get; set; }

        /// <summary>Gets or sets the stored exclusive bound.</summary>
        public DateTime? End { get; set; }
    }

    /// <summary>Supplies independent rule-local exception rows.</summary>
    public sealed class ValueExclusion : ValueWindow;

    /// <summary>Supplies finite raw duration sections.</summary>
    public class ValueSection : ValueWindow
    {
        /// <summary>Gets or sets the closed section form.</summary>
        public GraphDurationSectionKind Kind { get; set; }

        /// <summary>Gets or sets the raw constant or affine basis.</summary>
        public TimeSpan Duration { get; set; }

        /// <summary>Gets or sets the stored UTC reference instant.</summary>
        public DateTime Origin { get; set; }

        /// <summary>Gets or sets the exact signed rate numerator.</summary>
        public long Change { get; set; }

        /// <summary>Gets or sets the positive exact rate denominator.</summary>
        public long Elapsed { get; set; }
    }

    /// <summary>Supplies another actual native duration source in the same named profile.</summary>
    public sealed class ValueOtherSection : ValueSection;

    /// <summary>Supplies stored inputs for structured UTC and calendar rules.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ValueRule : ValueWindow
    {
        /// <summary>Gets or sets the exact elapsed UTC period input.</summary>
        public long PeriodTicks { get; set; }

        /// <summary>Gets or sets the calendar interval input.</summary>
        public int Interval { get; set; }
    }

    /// <summary>Injects a real command-boundary failure after public execution has begun.</summary>
    private sealed class FeatureReadFailure : DbCommandInterceptor
    {
        private readonly Exception _failure;

        public FeatureReadFailure(
            Exception failure
        )
        {
            _failure = failure;
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (command.CommandText.Contains("ValueEdges", StringComparison.Ordinal))
            {
                throw _failure;
            }

            return ValueTask.FromResult(result);
        }
    }
}
