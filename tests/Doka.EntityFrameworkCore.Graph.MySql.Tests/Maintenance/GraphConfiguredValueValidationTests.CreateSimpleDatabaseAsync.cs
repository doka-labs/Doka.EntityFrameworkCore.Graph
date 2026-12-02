namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphConfiguredValueValidationTests
{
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
}
