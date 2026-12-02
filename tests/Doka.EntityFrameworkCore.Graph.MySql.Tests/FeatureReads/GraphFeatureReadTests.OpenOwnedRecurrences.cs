namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphFeatureReadTests
{
    /// <summary>Joins every rule and rule-local exception with its actual page owner in bounded batches.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task OpenOwnedRecurrences_MultiOwnerRulesAndExceptions_KeepNativePageCorrespondence(
        string target,
        bool scoped
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, scoped, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var request = Request(context);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 4096 },
            cancellationToken);

        await using var source = new MySqlGraphReadSource<FeatureScope, string, string>(request);
        await source.InitializeAsync(execution, cancellationToken);
        IGraphFeatureReadSource<string> features = source.Features(execution, cancellationToken);
        var edge = Find(request, typeof(FeatureEdge));
        var rule = Find(request, typeof(FeatureRule));
        var exception = Find(request, typeof(FeatureExclusion));
        using var originals = features.Open(edge, []);
        using var owners = await originals.ReadAsync(128, cancellationToken);
        Assert.NotNull(owners);
        using var observation = database.Probe.Observe();

        // Act
        using var rules = features.OpenOwnedRecurrences(rule, owners);
        using var rulePage = await rules.ReadAsync(128, cancellationToken);
        Assert.NotNull(rulePage);
        using var exceptions = features.OpenOwned(
            exception,
            rulePage,
            Roles(exception, GraphRoleKind.ValidityStart, GraphRoleKind.ValidityEnd));

        using var exceptionPage = await exceptions.ReadAsync(128, cancellationToken);
        Assert.NotNull(exceptionPage);
        var commands = database
            .Probe
            .Commands
            .Where(command => command.Kind == "reader"
                && command.Sql.Contains("FeatureRules", StringComparison.Ordinal)
                && !command.Sql.Contains("information_schema", StringComparison.OrdinalIgnoreCase))
            .ToArray();

        // Assert
        Assert.Equal(24, owners.Count);
        Assert.Equal(24, rulePage.Count);
        Assert.Equal(Enumerable.Range(0, 24), rulePage.Rows.Select(row => row.OwnerOrdinal));
        Assert.Equal(24, exceptionPage.Count);
        Assert.Equal(Enumerable.Range(0, 24), exceptionPage.Rows.Select(row => row.OwnerOrdinal));
        Assert.All(
            rulePage.Rows,
            row =>
            {
                Assert.Equal(2, row.Values.Length);
                Assert.IsType<GraphRecurrence.UtcPeriodic>(row.Values[0]);
                Assert.False(Assert.IsType<bool>(row.Values[1]));
            });

        Assert.All(exceptionPage.Rows, row => Assert.Equal(2, row.Values.Length));
        Assert.Equal(4, commands.Length);
        Assert.All(commands, command => Assert.True(command.HasTransaction));
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Throws<GraphQueryException>(() => features.Open(exception, []));
    }
}
