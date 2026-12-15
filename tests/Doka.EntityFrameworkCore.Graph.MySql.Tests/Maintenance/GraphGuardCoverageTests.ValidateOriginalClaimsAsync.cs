namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphGuardCoverageTests
{
    /// <summary>Authoritative identity conflicts are visible before any derived generation can hide them.</summary>
    [Theory]
    [MemberData(nameof(OriginalClaims))]
    public async Task
        ValidateOriginalClaimsAsync_UninitializedStructure_RejectsDistinctPhysicalOriginalsWithOneLogicalIdentity(
            string target,
            string mode,
            bool valid
        )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            model => ConfigureOriginalClaims(model, mode),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            context,
            "INSERT INTO `MaintGraphs` (`Id`) VALUES (7), (99)",
            cancellationToken);

        await MaintenanceFixture.ExecuteAsync(
            context,
            """
            INSERT INTO `MaintNodes` (`StorageId`, `GraphId`, `Id`, `Enabled`, `Payload`)
            VALUES (UNHEX('11111111111111111111111111111111'), 7, 'first', 1, 'ok'),
            (UNHEX('22222222222222222222222222222222'), 7, 'second', 1, 'ok'),
            (UNHEX('99999999999999999999999999999999'), 99, 'first', 1, 'ok')
            """,
            cancellationToken);

        await MaintenanceFixture.ExecuteAsync(context, FirstOriginalClaimSql(mode), cancellationToken);
        if (mode is not "alias")
        {
            await MaintenanceFixture.ExecuteAsync(context, SecondOriginalClaimSql(mode), cancellationToken);
        }

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var named = mode is "named" or "alias" or "disjoint";
        var binding = GraphBinding.Create(
            context,
            named
                ? typeof(NamedOriginalClaimGraph)
                : typeof(SimpleOriginalClaimGraph));

        using var observation = database.Probe.Observe();

        // Act
        var result = named
            ? await ValidateOriginalClaimsAsync(
                context
                    .Graph<NamedOriginalClaimGraph>()
                    .InGraph(7L),
                cancellationToken)
            : await ValidateOriginalClaimsAsync(
                context
                    .Graph<SimpleOriginalClaimGraph>()
                    .InGraph(7L),
                cancellationToken);

        var commands = database.Probe.Commands.ToArray();

        // Assert
        Assert.Equal(valid, result.Valid);
        Assert.Equal(GraphValidationAreas.Structure, result.Areas);
        Assert.Equal(
            mode is "alias"
                ? 2
                : 1,
            binding.Descriptor.Sources.Count(source => source.Kind is GraphSourceKind.Edge));

        if (!valid)
        {
            Assert.Contains(GraphValidationCode.EdgeIdentity, result.Codes);
        }

        Assert.DoesNotContain(
            commands,
            command => command.Sql.StartsWith("INSERT ", StringComparison.Ordinal)
                || command.Sql.StartsWith("UPDATE ", StringComparison.Ordinal)
                || command.Sql.StartsWith("DELETE ", StringComparison.Ordinal));

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    private static string FirstOriginalClaimSql(
        string mode
    )
    {
        var kind = mode is "reversed-undirected"
            ? "U"
            : "D";

        return $$"""
            INSERT INTO `MaintOriginals` (`StorageId`, `GraphId`, `From`, `To`, `Kind`, `Enabled`)
            VALUES (UNHEX('AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA'), 7, 'first', 'second', '{{kind}}', 1)
            """;
    }

    private static string SecondOriginalClaimSql(
        string mode
    )
    {
        var second = mode switch
        {
            "disjoint" => "99, 'FIRST', 'first', 'D'",
            "reversed-undirected" => "7, 'SECOND', 'FIRST', 'U'",
            _ => "7, 'FIRST', 'SECOND', 'D'",
        };

        return $$"""
            INSERT INTO `MaintOriginals` (`StorageId`, `GraphId`, `From`, `To`, `Kind`, `Enabled`)
            VALUES (UNHEX('BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB'), {{second}}, 1)
            """;
    }
}
