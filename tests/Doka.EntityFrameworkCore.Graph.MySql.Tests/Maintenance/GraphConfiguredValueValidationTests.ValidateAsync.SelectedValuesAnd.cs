namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphConfiguredValueValidationTests
{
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
}
