namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed class GraphGlobalFilterTests
{
    private static readonly string[] s_expectedStringHostEnabledHostTenant = ["HostEnabled", "HostTenant"];

    private readonly GraphDatabaseFixture _fixture;

    public GraphGlobalFilterTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    public static TheoryData<string, long, bool, bool> TenantCases
    {
        get
        {
            var cases = new TheoryData<string, long, bool, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, 1, false, false);
                cases.Add(target.Alias, 1, true, true);
                cases.Add(target.Alias, 2, false, true);
            }

            return cases;
        }
    }

    public static TheoryData<string, bool> RuleEngines
    {
        get
        {
            var cases = new TheoryData<string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, false);
                cases.Add(target.Alias, true);
            }

            return cases;
        }
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    [Theory]
    [MemberData(nameof(TenantCases))]
    public async Task CanReachAsync_NamedHost_FiltersBindCurrentTenantAndFlagsWithoutLeakingTheFirstContext(
        string target,
        long tenant,
        bool includeDisabled,
        bool expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            hostFilters: true,
            configure: null,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using (var seed = database.CreateContext())
        {
            seed.Add(new NativeGraphInstance { Id = 7 });
            seed.AddRange(
                new NativeNode
                {
                    GraphId = 7,
                    Id = 1,
                    TenantId = 1,
                    Enabled = true,
                },
                new NativeNode
                {
                    GraphId = 7,
                    Id = 2,
                    TenantId = 1,
                    Enabled = true,
                },
                new NativeNode
                {
                    GraphId = 7,
                    Id = 3,
                    TenantId = 2,
                    Enabled = true,
                },
                new NativeNode
                {
                    GraphId = 7,
                    Id = 4,
                    TenantId = 2,
                    Enabled = true,
                });

            seed.AddRange(
                new NativeEdge
                {
                    GraphId = 7,
                    FromId = 1,
                    ToId = 2,
                    TenantId = 1,
                    Enabled = false,
                },
                new NativeEdge
                {
                    GraphId = 7,
                    FromId = 3,
                    ToId = 4,
                    TenantId = 2,
                    Enabled = true,
                });

            await seed.SaveChangesAsync(cancellationToken);
        }

        await using var first = database.CreateContext(
            tenant: tenant == 1
                ? 2
                : 1);

        var cachedModel = first.Model;

        // WHY: EF keeps models in a size-limited memory cache that this assembly's tests share and skips storing a
        // model when it is full, so the shared model is passed explicitly instead of through that cache.
        await using var context = database.CreateContext(tenant, model: cachedModel);
        context.IncludeDisabled = includeDisabled;
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var source = tenant == 1
            ? 1L
            : 3L;

        var destination = tenant == 1
            ? 2L
            : 4L;

        var otherTenantNode = tenant == 1
            ? 3L
            : 1L;

        using var observation = database.Probe.Observe();

        // Act
        var reachable = await context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .CanReachAsync(source, destination, cancellationToken);

        var hidden = await context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .ContainsNodeAsync(otherTenantNode, cancellationToken);

        // Assert
        Assert.Equal(expected, reachable);
        Assert.False(hidden);
        Assert.Same(cachedModel, context.Model);
        Assert.Equal(
            s_expectedStringHostEnabledHostTenant,
            context.Model.FindEntityType(typeof(NativeNode))!
                .GetDeclaredQueryFilters()
                .Select(filter => filter.Key)
                .Order(StringComparer.Ordinal));

        Assert.Contains(
            database.Probe.Commands,
            command => command.Parameters.Any(parameter
                => parameter.Name.Contains("TenantId", StringComparison.Ordinal)
                && parameter.Value is long value
                && value == tenant));

        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    [Theory]
    [MemberData(nameof(RuleEngines))]
    public async Task CanReachAsync_DbSetProperty_FilterDependenciesRequireActualTransactionalNativeTables(
        string target,
        bool myIsam
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            myIsam
                ? NativeGraphDefinitions.ConfigureMyIsamRules
                : NativeGraphDefinitions.ConfigureInnoDbRules,
            accessRuleFilter: true,
            hostFilters: false,
            cancellationToken: cancellationToken);

        await using (var seed = database.CreateContext())
        {
            seed.Add(new NativeGraphInstance { Id = 7 });
            seed.AddRange(
                new NativeNode
                {
                    GraphId = 7,
                    Id = 1,
                },
                new NativeNode
                {
                    GraphId = 7,
                    Id = 2,
                });

            seed.Add(
                new NativeEdge
                {
                    GraphId = 7,
                    FromId = 1,
                    ToId = 2,
                });

            seed.AddRange(
                new NativeAccessRule
                {
                    TenantId = 9,
                    GraphId = 7,
                    NodeId = 1,
                },
                new NativeAccessRule
                {
                    TenantId = 9,
                    GraphId = 7,
                    NodeId = 2,
                });

            await seed.SaveChangesAsync(cancellationToken);
        }

        await using var context = database.CreateContext(tenant: 9);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var answer = false;
        using var observation = database.Probe.Observe();

        // Act
        var error = await Record.ExceptionAsync(async () => answer = await context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .CanReachAsync(1, 2, cancellationToken));

        // Assert
        if (myIsam)
        {
            var qualification = Assert.IsType<GraphQueryException>(error);
            Assert.Equal(GraphQueryFailureReason.IncompatibleReadView, qualification.Reason);
            Assert.False(answer);
            Assert.DoesNotContain(
                database.Probe.Commands,
                command => command.Sql.Contains("FROM `NativeNodes`", StringComparison.Ordinal));
        }
        else
        {
            Assert.Null(error);
            Assert.True(answer);
            Assert.Contains(
                database.Probe.Commands,
                command => command.Sql.Contains("`NativeAccessRules`", StringComparison.Ordinal));
        }

        Assert.Contains(
            database.Probe.Commands,
            command => command.Sql.Contains("information_schema.TABLES", StringComparison.Ordinal)
                && command.Parameters.Any(parameter => Equals(parameter.Value, "NativeAccessRules")));

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }
}
