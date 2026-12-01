namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphSetLookupTests
{
    /// <summary>Builds only each live role's consumed tuple while retaining the existing three roles.</summary>
    /// <param name="target">The native database target.</param>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task ToListAsync_OrdinaryReachableProducer_IndexesOnlyItsActualRolePurposes(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await GraphDirectReadTests.SeedLiteralAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var scope = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural();

        using var observation = database.Probe.Observe();

        // Act
        var reached = await scope
            .ReachableFrom(1)
            .SelectConnections()
            .OrderBy(connection => connection.Node.Key)
            .ToListAsync(cancellationToken);

        var creates = database
            .Probe
            .Commands
            .Where(command => command.Sql.StartsWith(
                    "CREATE TEMPORARY TABLE",
                    StringComparison.Ordinal)
                && command.Sql.Contains("`Direct`", StringComparison.Ordinal))
            .Select(command => command.Sql)
            .ToArray();

        // Assert
        Assert.Equal(new long[] { 2, 3, 4, 5 }, reached.Select(connection => connection.Node.Key));
        Assert.Equal(s_expectedBoolTrueTrueFalseFalse, reached.Select(connection => connection.IsDirect));
        Assert.Equal(3, creates.Length);
        Assert.Contains("KEY `DokaLookup0` (`O0`, `K0`)", creates[0], StringComparison.Ordinal);
        Assert.Contains("KEY `DokaLookup1` (`K0`)", creates[0], StringComparison.Ordinal);
        Assert.Contains("KEY `DokaLookup0` (`K0`)", creates[1], StringComparison.Ordinal);
        Assert.DoesNotContain("DokaLookup1", creates[1], StringComparison.Ordinal);
        Assert.Contains("KEY `DokaLookup0` (`O0`, `K0`)", creates[2], StringComparison.Ordinal);
        Assert.DoesNotContain("DokaLookup1", creates[2], StringComparison.Ordinal);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    /// <summary>Rejects incomplete, prefixed, unique, hidden and undeclared installed result indexes.</summary>
    /// <param name="target">The native database target.</param>
    /// <param name="drift">The independent native inventory corruption.</param>
    [Theory]
    [MemberData(nameof(DriftCases))]
    public async Task ToListAsync_InstalledResultLookupInventoryDrift_RejectsBeforeResultWrites(
        string target,
        string drift
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model =>
            {
                Configure(model, "composite", true);
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await GraphNativeIdentityTests.SeedCompositeAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        var change = drift switch
        {
            "missing" => "DROP INDEX `DokaLookup0`",
            "prefix" => "DROP INDEX `DokaLookup0`, ADD KEY `DokaLookup0` (`K0`,`K1`(8))",
            "unique" => "DROP INDEX `DokaLookup0`, ADD UNIQUE KEY `DokaLookup0` (`K0`,`K1`)",
            "hidden" => $$"""
                ALTER INDEX `DokaLookup0` {{(database.Target.IsMariaDb ? "IGNORED" : "INVISIBLE")}}
                """,
            _ => "ADD KEY `UndeclaredResultLookup` (`Direct`)",
        };

        await context.Database.OpenConnectionAsync(cancellationToken);

        await using (var command = context
            .Database
            .GetDbConnection()
            .CreateCommand())
        {
            command.CommandText = $$"""
                ALTER TABLE {{
                    context
                        .GetService<ISqlGenerationHelper>()
                        .DelimitIdentifier("LookupResultVisited")
                }} {{change}}
                """;

            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var scope = context
            .Graph<NativeCompositeGraph>()
            .InGraph(new NativeScopeKey(1, 7))
            .Structural();

        using var observation = database.Probe.Observe();

        // Act
        var failure = await Assert.ThrowsAsync<GraphQueryException>(() => scope.Nodes.ToListAsync(cancellationToken));

        // Assert
        Assert.Equal(GraphQueryFailureReason.UnsupportedCombination, failure.Reason);
        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql.StartsWith(
                    "INSERT INTO",
                    StringComparison.Ordinal)
                && command.Sql.Contains("LookupResult", StringComparison.Ordinal));

        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql.StartsWith(
                "CREATE TEMPORARY TABLE",
                StringComparison.Ordinal));

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }
}
