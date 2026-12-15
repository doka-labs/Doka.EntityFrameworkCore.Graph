namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphConfiguredValueValidationTests
{
    /// <summary>Pairs real selected servers with independent effective-value and complete-group cases.</summary>
    public static TheoryData<string, string, long, int> Values
    {
        get
        {
            var result = new TheoryData<string, string, long, int>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var scenario in new[]
                    {
                        "ordinary",
                        "cost-zero",
                        "cost-signed",
                        "cost-fallback",
                        "cost-decimal-zero",
                        "cost-decimal-signed",
                        "cost-long-negative",
                        "cost-decimal-negative",
                        "cost-missing",
                        "cost-two-roles",
                        "window-unbounded",
                        "window-absent",
                        "window-owner-scope",
                        "window-converter",
                        "window-converter-reversed",
                        "duration-zero",
                        "duration-negative",
                        "transfer-zero",
                        "transfer-negative",
                        "wait-negative",
                        "mode-valid",
                        "mode-invalid",
                        "profile-gap-outside",
                        "profile-cross-page",
                        "profile-cross-source-conflict",
                        "profile-named-separation",
                        "profile-nonfifo-allowed",
                        "profile-nonfifo-required",
                        "profile-affine-negative-basis",
                        "recurrence-period-valid",
                        "recurrence-period-invalid",
                        "calendar-error-policies-valid",
                        "calendar-pattern-invalid",
                        "rule-local-exceptions",
                    })
                {
                    var invalid = scenario is "cost-long-negative"
                        or "cost-decimal-negative"
                        or "cost-missing"
                        or "cost-two-roles"
                        or "window-converter-reversed"
                        or "window-owner-scope"
                        or "duration-negative"
                        or "wait-negative"
                        or "mode-invalid"
                        or "profile-cross-source-conflict"
                        or "profile-nonfifo-required"
                        or "recurrence-period-invalid"
                        or "calendar-pattern-invalid"
                        or "rule-local-exceptions";

                    result.Add(
                        target.Alias,
                        scenario,
                        true switch
                        {
                            _ when scenario is "transfer-negative" => 2,
                            _ when invalid => 1,
                            _ => 0,
                        },
                        128);
                }

                result.Add(target.Alias, "cost-page-cap", 70, 0);
                result.Add(target.Alias, "cost-page-cap", 70, 2);
            }

            return result;
        }
    }

    /// <summary>Uses independent resource limits rather than elapsed performance thresholds.</summary>
    public static TheoryData<string, string> Budgets
    {
        get
        {
            var result = new TheoryData<string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                result.Add(target.Alias, "work");
                result.Add(target.Alias, "retained");
                result.Add(target.Alias, "elapsed");
            }

            return result;
        }
    }

    /// <summary>Runs one cancellation or injected-fault case for each selected server.</summary>
    public static TheoryData<string> NativeTargets
    {
        get
        {
            var result = new TheoryData<string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                result.Add(target.Alias);
            }

            return result;
        }
    }

    /// <summary>Checks both owner layouts and both allowed undirected endpoint representations.</summary>
    public static TheoryData<string, bool, bool> SimpleOwners
    {
        get
        {
            var result = new TheoryData<string, bool, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                result.Add(target.Alias, false, false);
                result.Add(target.Alias, false, true);
                result.Add(target.Alias, true, false);
                result.Add(target.Alias, true, true);
            }

            return result;
        }
    }

    /// <summary>Qualifies both bounded global scan and root-query chunk consumers.</summary>
    public static TheoryData<string, bool> GlobalAtomicOwners
    {
        get
        {
            var result = new TheoryData<string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                result.Add(target.Alias, false);
                result.Add(target.Alias, true);
            }

            return result;
        }
    }

    /// <summary>Qualifies both read roles and the actual named-section association in generated metadata.</summary>
    public static TheoryData<string, bool> CompiledModels
    {
        get
        {
            var result = new TheoryData<string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                result.Add(target.Alias, false);
                result.Add(target.Alias, true);
            }

            return result;
        }
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    private async Task<NativeDatabase> CreateAsync(
        string target,
        string scenario,
        CancellationToken cancellationToken
    )
    {
        var database = await _servers.CreateDatabaseAsync(
            target,
            model => Configure(model, scenario),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        try
        {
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
                VALUES (1, 7, 0, NULL), (2, 7, 0, NULL), (3, 99, 0, NULL), (4, 99, 0, NULL)
                """,
                cancellationToken);

            var count = scenario is "cost-page-cap"
                ? 70
                : 1;

            for (var index = 0; index < count; index++)
            {
                await MaintenanceFixture.ExecuteAsync(context, ScenarioEdgeSql(scenario, index), cancellationToken);
            }

            var outside = scenario is "window-owner-scope"
                ? "outside"
                : "edge1";

            await MaintenanceFixture.ExecuteAsync(
                context,
                $$"""
                INSERT INTO `ValueEdges` (`Storage`, `GraphId`, `Id`, `From`, `To`, `Cost`, `DecimalCost`,
                `WriteCost`, `DurationTicks`, `Start`, `End`, `Present`, `Mode`, `Enabled`)
                VALUES (900, 99, '{{outside}}', 3, 4, 1, 1.25, 900, 0, NULL, NULL, 1, 0, 1)
                """,
                cancellationToken);

            if (scenario is "window-owner-scope")
            {
                await MaintenanceFixture.ExecuteAsync(
                    context,
                    """
                    INSERT INTO `ValueEdges` (`Storage`, `GraphId`, `Id`, `From`, `To`, `Cost`,
                    `DecimalCost`, `WriteCost`, `DurationTicks`, `Start`, `End`, `Present`, `Mode`,
                    `Enabled`)
                    VALUES (901, 7, 'hidden', 1, 2, 1, 1.25, 900, 0, NULL, NULL, 1, 0, 0)
                    """,
                    cancellationToken);

                await MaintenanceFixture.ExecuteAsync(
                    context,
                    """
                    INSERT INTO `ValueWindows` (`Id`, `GraphId`, `Edge`, `Start`, `End`)
                    VALUES (1, 7, 'EDGE1', '2026-01-01 01:00:00', '2026-01-01 03:00:00'), (2, 99, 'outside',
                    '2026-01-01 01:00:00', '2026-01-01 03:00:00'), (3, 7, 'hidden', '2026-01-01 01:00:00',
                    '2026-01-01 03:00:00')
                    """,
                    cancellationToken);
            }

            if (scenario.StartsWith("profile-", StringComparison.Ordinal))
            {
                await SeedProfileAsync(context, scenario, cancellationToken);
            }

            if (scenario.StartsWith("recurrence-", StringComparison.Ordinal)
                || scenario.StartsWith("calendar-", StringComparison.Ordinal)
                || scenario is "rule-local-exceptions")
            {
                await MaintenanceFixture.ExecuteAsync(
                    context,
                    """
                    INSERT INTO `ValueRules` (`Id`, `GraphId`, `Edge`, `Start`, `End`, `PeriodTicks`,
                    `Interval`)
                    VALUES (1, 7, 'EDGE1', '2026-01-01', '2026-01-02', 864000000000, 1)
                    """,
                    cancellationToken);

                if (scenario is "rule-local-exceptions")
                {
                    await MaintenanceFixture.ExecuteAsync(
                        context,
                        """
                        INSERT INTO `ValueRules` (`Id`, `GraphId`, `Edge`, `Start`, `End`, `PeriodTicks`,
                        `Interval`)
                        VALUES (2, 7, 'edge1', '2026-01-01', '2026-01-02', 864000000000, 1)
                        """,
                        cancellationToken);

                    await MaintenanceFixture.ExecuteAsync(
                        context,
                        """
                        INSERT INTO `ValueExceptions` (`Id`, `GraphId`, `Rule`, `Start`, `End`)
                        VALUES (1, 7, 1, '2026-01-01', '2026-01-02')
                        """,
                        cancellationToken);
                }
            }

            return database;
        }
        catch
        {
            await database.DisposeAsync();

            throw;
        }
    }

    private static string ScenarioEdgeSql(
        string scenario,
        int index
    )
    {
        var id = (index + 1).ToString(CultureInfo.InvariantCulture);
        var missing = scenario is "cost-missing" or "cost-fallback"
            ? "NULL"
            : "1";

        var absent = scenario is "window-absent"
            ? "0"
            : "1";

        var start = scenario.StartsWith("window-converter", StringComparison.Ordinal)
            ? "'2026-01-01 01:00:00'"
            : "NULL";

        var end = scenario.StartsWith("window-converter", StringComparison.Ordinal)
            ? "'2026-01-01 03:00:00'"
            : "NULL";

        return $$"""
            INSERT INTO `ValueEdges` (`Storage`, `GraphId`, `Id`, `From`, `To`, `Cost`,
            `DecimalCost`, `WriteCost`, `DurationTicks`, `Start`, `End`, `Present`, `Mode`,
            `Enabled`)
            VALUES ({{id}}, 7, 'edge{{id}}', 1, 2, {{missing}}, 1.25, 900, 0, {{start}}, {{end}},
            {{absent}}, 0, 1)
            """;
    }
}
