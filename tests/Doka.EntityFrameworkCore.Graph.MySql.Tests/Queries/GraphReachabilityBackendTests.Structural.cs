namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphReachabilityBackendTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Observes qualified workset execution for each actual narrow-recursion exclusion.</summary>
    /// <param name="target">The selected MariaDB target.</param>
    /// <param name="profile">The one mapping or request condition under inspection.</param>
    [Theory]
    [MemberData(nameof(ExclusionProfiles))]
    public async Task Structural_NativeRecursionExclusions_KeepARealWorksetRouteAndHonestNoIoInspection(
        string target,
        string profile
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        Action<ModelBuilder> configure = profile switch
        {
            "source-filter" => ConfigureSourceFilter,
            "inheritance" => ConfigureInheritance,
            "shared-table" => ConfigureSharedTable,
            "joined-endpoint" => ConfigureJoinedRoute,
            "self-rule" => ConfigureSelfRule,
            _ => NativeGraphDefinitions.ConfigureScalar,
        };

        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure,
            hostFilters: profile == "global-filter",
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedExclusionAsync(database, profile, cancellationToken);
        await using var context = database.CreateContext();

        // Act
        ExclusionObservation result;

        if (profile == "joined-endpoint")
        {
            var scope = context
                .Graph<NativeJoinedGraph>()
                .InGraph(7)
                .Structural();

            result = await RunExclusionAsync(
                database,
                scope,
                s_joinedFirst,
                s_joinedLast,
                s_joinedLast,
                s_joinedFirst,
                cancellationToken);
        }
        else
        {
            var scope = profile switch
            {
                "inheritance" => context
                    .Graph<InheritanceRouteGraph>()
                    .InGraph(7),
                "shared-table" => context
                    .Graph<SharedTableRouteGraph>()
                    .InGraph(7),
                "self-rule" => context
                    .Graph<SelfRuleRouteGraph>()
                    .InGraph(7),
                _ => context
                    .Graph<NativeDirectedGraph>()
                    .InGraph(7),
            };

            scope = scope.Structural();

            if (profile == "work-cap")
            {
                scope = scope.WithQueryOptions(new GraphQueryOptions { MaxExaminedTransitions = 10000 });
            }
            else if (profile == "state-cap")
            {
                scope = scope.WithQueryOptions(new GraphQueryOptions { MaxRetainedSearchStates = 10000 });
            }

            result = await RunExclusionAsync(
                database,
                scope,
                1,
                4,
                1,
                6,
                cancellationToken);
        }

        // Assert
        Assert.Equal(GraphSupportStatus.Conditional, result.Support.Status);
        Assert.Contains(result.Support.Requirements, requirement => requirement.Code == "TemporaryWorksetRequired");
        Assert.DoesNotContain(
            result.Support.Requirements,
            requirement => requirement.Code == "NativeRecursiveCompletenessRequired");

        Assert.Empty(result.InspectionCommands);
        Assert.Equal(ConnectionState.Closed, result.ConnectionBeforeExecution);
        Assert.True(result.Positive.Answer);
        Assert.False(result.Negative.Answer);
        AssertClosedReadersAndNoHosts(result.Positive);
        AssertClosedReadersAndNoHosts(result.Negative);
        AssertSelectedRoute(result.Positive.Commands, "temporary");
        AssertSelectedRoute(result.Negative.Commands, "temporary");
        Assert.True(result.HostTransactionPreserved);
        Assert.Empty(context.ChangeTracker.Entries());

        if (profile == "global-filter")
        {
            Assert.Contains(
                result.Positive.Commands,
                command => command.Sql.Contains("Enabled", StringComparison.Ordinal)
                    && command.Sql.Contains("TenantId", StringComparison.Ordinal));
        }
    }
}
