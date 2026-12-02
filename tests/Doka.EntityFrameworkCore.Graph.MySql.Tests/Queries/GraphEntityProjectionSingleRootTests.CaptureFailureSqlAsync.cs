namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphEntityProjectionSingleRootTests
{
    /// <summary>Checks filtered named projections, graph identity ordering and detached native Host output.</summary>
    /// <param name="target">The selected native server profile.</param>
    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task CaptureFailureSqlAsync_NamedHostProjections_KeepNativeFiltersHiddenKeyOrderAndDetachedEntities(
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
            cancellationToken: cancellationToken);

        await SeedAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var scope = context
            .Graph<ProjectionGraph>()
            .InGraph(7)
            .Structural();

        using var observation = database.Probe.Observe();

        // Act
        var entities = await CaptureFailureSqlAsync(
            database,
            operationCancellationToken => scope
                .Nodes
                .SelectEntities<ProjectedHost>()
                .OrderBy(_ => 0)
                .ToListAsync(operationCancellationToken),
            operationCancellationToken: cancellationToken);

        // Assert
        Assert.Equal(new long[] { 92, 11 }, entities.Select(entity => entity.Id));
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(2, database.Probe.HostMaterializations);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);

        if (!context.Database.IsMariaDb())
        {
            var tables = database
                .Probe
                .Commands
                .Select(command => Regex.Match(
                    command.Sql,
                    "^CREATE TEMPORARY TABLE (?<table>`[^`]+`)",
                    RegexOptions.CultureInvariant))
                .Where(match => match.Success)
                .Select(match => match.Groups["table"].Value)
                .ToArray();

            Assert.NotEmpty(tables);

            // WHY: The native output envelope does not retain EF tags; actual Host/result roots identify this read.
            var output = Assert.Single(
                database.Probe.Commands,
                command => command.Kind == "reader"
                    && command.Sql.Contains("`ProjectedHosts`", StringComparison.Ordinal)
                    && command.Sql.Contains("LATERAL", StringComparison.OrdinalIgnoreCase)
                    && tables.Any(table => command.Sql.Contains(table, StringComparison.Ordinal)));

            Assert.Contains(tables, table => output.Sql.Contains(table, StringComparison.Ordinal));
            Assert.All(
                tables,
                table => Assert.InRange(
                    Regex.Count(
                        output.Sql,
                        Regex.Escape(table),
                        RegexOptions.CultureInvariant),
                    0,
                    1));

            Assert.Contains("LATERAL", output.Sql, StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>Qualifies source-owned Host projections through plain EF without any Graph registration.</summary>
    /// <param name="target">The selected native server profile.</param>
    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task CaptureFailureSqlAsync_OrdinaryEfSourceOwnedNavigationProjection_PreservesFiltersOrderAndEntities(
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
            cancellationToken: cancellationToken);

        await SeedAsync(database, cancellationToken, overlappingClaim: true);
        await using var context = HostOnly(database);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var query = OrdinaryQuery(context, projectWithinSource: true);
        _output.WriteLine(query.ToQueryString());
        using var observation = database.Probe.Observe();

        // Act
        var entities = await CaptureFailureSqlAsync(
            database,
            query.ToListAsync,
            operationCancellationToken: cancellationToken);

        // Assert
        Assert.Equal(new long[] { 92, 11 }, entities.Select(entity => entity.Id));
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(2, database.Probe.HostMaterializations);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }
}
