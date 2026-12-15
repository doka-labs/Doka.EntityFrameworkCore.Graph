namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphBroadWorksetTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Executes the public DB-workset route against native CI keys, cycles and foreign graph scopes.</summary>
    /// <param name="target">The native database target.</param>
    /// <param name="installed">Whether public traversal uses installed worksets.</param>
    /// <param name="broadScope">Whether graph scopes require operation-only physical ownership.</param>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task GetRelationalTypeMapping_Public_CanReachPreservesBroadNativeIdentityAndMatchesTheReferenceRoute(
        string target,
        bool installed,
        bool broadScope
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, installed, broadScope),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var values = await SeedAsync(database, broadScope, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        // Act
        List<Dictionary<string, object?>> graphEquality = [];

        if (broadScope)
        {
            var scopeMapping =
                context.Model.FindEntityType(typeof(BroadInstance))!.FindProperty(nameof(BroadInstance.Scope))!
                    .GetRelationalTypeMapping();

            graphEquality = await GraphSetLookupTests.RowsAsync(
                context,
                "SELECT `StorageId`,(`Scope`=@alias) AS `Equal` FROM `BroadGraphs` ORDER BY `StorageId`",
                [new MySqlGraphParameter("alias", scopeMapping, values.GraphAlias, false)],
                cancellationToken);
        }

        var result = broadScope
            ? await PublicAsync(
                database,
                context
                    .Graph<BroadScopeGraph>()
                    .InGraph(values.GraphAlias)
                    .Structural(),
                values,
                cancellationToken)
            : await PublicAsync(
                database,
                context
                    .Graph<BroadNodeGraph>()
                    .InGraph(7L)
                    .Structural(),
                values,
                cancellationToken);

        var foreign = broadScope
            ? await context
                .Graph<BroadScopeGraph>()
                .InGraph(values.OtherGraph)
                .Structural()
                .WithQueryOptions(new GraphQueryOptions { MaxExaminedTransitions = 1000 })
                .CanReachAsync(values.Start, values.End, cancellationToken)
            : await context
                .Graph<BroadNodeGraph>()
                .InGraph(8L)
                .Structural()
                .WithQueryOptions(new GraphQueryOptions { MaxExaminedTransitions = 1000 })
                .CanReachAsync(values.Start, values.End, cancellationToken);

        var remaining = installed
            ? await RemainingAsync(context, cancellationToken)
            : 0;

        // Assert
        if (broadScope)
        {
            Assert.Equal(
                new[] { (1L, true), (2L, false) },
                graphEquality.Select(row => (Convert.ToInt64(row["StorageId"], CultureInfo.InvariantCulture),
                    Convert.ToBoolean(row["Equal"], CultureInfo.InvariantCulture))));
        }

        Assert.True(result.Forward);
        Assert.True(result.Reverse);
        Assert.True(result.Self);
        Assert.False(result.Isolated);
        Assert.Equal(result.Forward, result.Reference);
        Assert.False(foreign);
        Assert.DoesNotContain(
            result.Commands,
            command => command
                .Sql
                .TrimStart()
                .StartsWith("WITH RECURSIVE", StringComparison.OrdinalIgnoreCase));

        Assert.Contains(
            result.Commands,
            command => command.Sql.StartsWith("SELECT EXISTS (SELECT 1 FROM", StringComparison.Ordinal)
                && command.Sql.Contains(") OR EXISTS (SELECT 1 FROM", StringComparison.Ordinal));

        Assert.Equal(
            installed,
            result.Commands.Any(command => command.Sql.StartsWith(
                "INSERT INTO `BroadOwner`",
                StringComparison.Ordinal)));

        Assert.Equal(
            !installed,
            result.Commands.Any(command => command.Sql.StartsWith("CREATE TEMPORARY TABLE", StringComparison.Ordinal)));

        Assert.Equal(0, remaining);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }
}
