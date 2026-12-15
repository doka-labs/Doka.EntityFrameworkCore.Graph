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

        foreach (var section in ProfileSections(scenario))
        {
            await InsertSectionAsync(context, section, cancellationToken);
        }
    }

    private static List<ProfileSection> ProfileSections(
        string scenario
    )
    {
        if (scenario is "profile-cross-page")
        {
            List<ProfileSection> pages = [];

            for (var index = 0; index < 70; index++)
            {
                pages.Add(
                    new ProfileSection(
                        "ValueSections",
                        index + 1,
                        "'2026-01-01'",
                        "'2026-01-02'",
                        "'00:00:00'",
                        0,
                        0,
                        1));
            }

            return pages;
        }

        if (scenario is "profile-affine-negative-basis")
        {
            return
            [
                new ProfileSection(
                    "ValueSections",
                    1,
                    "'2026-01-01'",
                    "'2026-01-02'",
                    "'-00:00:01'",
                    1,
                    1,
                    1),
            ];
        }

        if (scenario.StartsWith("profile-nonfifo", StringComparison.Ordinal))
        {
            return
            [
                new ProfileSection(
                    "ValueSections",
                    1,
                    "'2026-01-01'",
                    "'2026-01-01 12:00:00'",
                    "'02:00:00'",
                    0,
                    0,
                    1),
                new ProfileSection(
                    "ValueSections",
                    2,
                    "'2026-01-01 12:00:00'",
                    "'2026-01-02'",
                    "'00:00:00'",
                    0,
                    0,
                    1),
            ];
        }

        List<ProfileSection> sections =
        [
            new(
                "ValueSections",
                1,
                "'2026-01-01'",
                "'2026-01-02'",
                "'00:00:00'",
                0,
                0,
                1),
        ];

        if (scenario is "profile-cross-source-conflict" or "profile-named-separation")
        {
            sections.Add(
                new ProfileSection(
                    "ValueOtherSections",
                    1,
                    "'2026-01-01'",
                    "'2026-01-02'",
                    "'00:00:01'",
                    0,
                    0,
                    1));
        }

        return sections;
    }

    private static Task InsertSectionAsync(
        NativeContext context,
        ProfileSection section,
        CancellationToken cancellationToken
    ) => MaintenanceFixture.ExecuteAsync(
        context,
        $$"""
        INSERT INTO `{{section.Table}}` (`Id`, `GraphId`, `Edge`, `Start`, `End`, `Kind`, `Duration`, `Origin`,
        `Change`, `Elapsed`)
        VALUES ({{section.Id.ToString(CultureInfo.InvariantCulture)}}, 7, 'EDGE1', {{section.Start}}, {{section.End}},
        {{section.Kind.ToString(CultureInfo.InvariantCulture)}}, {{section.Duration}}, '2025-12-31',
        {{section.Change.ToString(CultureInfo.InvariantCulture)}},
        {{section.Elapsed.ToString(CultureInfo.InvariantCulture)}})
        """,
        cancellationToken);

    private readonly record struct ProfileSection(
        string Table,
        int Id,
        string Start,
        string End,
        string Duration,
        int Kind,
        long Change,
        long Elapsed
    );
}
