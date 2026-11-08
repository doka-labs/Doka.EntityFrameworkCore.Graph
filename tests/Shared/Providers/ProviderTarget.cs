namespace Doka.Graph.Providers.Tests;

/// <summary>Names one explicitly selected native engine and its independent SQL compatibility target.</summary>
internal sealed record ProviderTarget(
    string Alias,
    string? Image,
    int EngineMajor,
    int DatabaseLevel = 0,
    int EfLevel = 0
)
{
    private static readonly ProviderTarget[] s_primary =
    [
        new("sqlite", null, 3),
        new("sqlite-memory", null, 3),
        new("postgres15", "postgres:15.19-bookworm", 15),
        new("postgres16", "postgres:16.15-bookworm", 16),
        new("postgres17", "postgres:17.11-bookworm", 17),
        new("postgres18", "postgres:18.6-bookworm", 18),
    ];

    private static readonly ProviderTarget[] s_sqlServer =
    [
        new(
            "sqlserver2019-db150-ef150",
            "mcr.microsoft.com/mssql/server:2019-CU32-GDR12-ubuntu-20.04",
            15,
            150,
            150),
        new(
            "sqlserver2022-db150-ef150",
            "mcr.microsoft.com/mssql/server:2022-CU27-GDR1-ubuntu-22.04",
            16,
            150,
            150),
        new(
            "sqlserver2022-db160-ef150",
            "mcr.microsoft.com/mssql/server:2022-CU27-GDR1-ubuntu-22.04",
            16,
            160,
            150),
        new(
            "sqlserver2022-db160-ef160",
            "mcr.microsoft.com/mssql/server:2022-CU27-GDR1-ubuntu-22.04",
            16,
            160,
            160),
        new(
            "sqlserver2025-db150-ef150",
            "mcr.microsoft.com/mssql/server:2025-CU10-ubuntu-24.04",
            17,
            150,
            150),
        new(
            "sqlserver2025-db160-ef150",
            "mcr.microsoft.com/mssql/server:2025-CU10-ubuntu-24.04",
            17,
            160,
            150),
        new(
            "sqlserver2025-db160-ef160",
            "mcr.microsoft.com/mssql/server:2025-CU10-ubuntu-24.04",
            17,
            160,
            160),
        new(
            "sqlserver2025-db170-ef150",
            "mcr.microsoft.com/mssql/server:2025-CU10-ubuntu-24.04",
            17,
            170,
            150),
        new(
            "sqlserver2025-db170-ef160",
            "mcr.microsoft.com/mssql/server:2025-CU10-ubuntu-24.04",
            17,
            170,
            160),
        new(
            "sqlserver2025-db170-ef170",
            "mcr.microsoft.com/mssql/server:2025-CU10-ubuntu-24.04",
            17,
            170,
            170),
    ];

    internal bool IsSqlite => Alias is "sqlite" or "sqlite-memory";
    internal bool IsPostgres => Alias.StartsWith("postgres", StringComparison.Ordinal);
    internal bool IsSqlServer => Alias.StartsWith("sqlserver", StringComparison.Ordinal);

    internal IsolationLevel ReadIsolation => true switch
    {
        _ when IsSqlServer => IsolationLevel.Snapshot,
        _ when IsSqlite => IsolationLevel.Serializable,
        _ => IsolationLevel.RepeatableRead,
    };

    // WHY: Native write qualification needs predicate/range protection as well as a consistent read snapshot.
    internal static IsolationLevel MutationIsolation => IsolationLevel.Serializable;

    /// <summary>Resolves an explicitly selected workload through the existing native image catalog.</summary>
    internal static ProviderTarget Resolve(
        string alias
    ) => s_primary
            .Concat(s_sqlServer)
            .SingleOrDefault(target => target.Alias == alias)
        ?? throw new InvalidOperationException("Unknown native Graph provider target: " + alias);

    /// <summary>
    /// Resolves selection once per discovery call and rejects unknown aliases instead of losing cases.
    /// </summary>
    internal static IReadOnlyList<ProviderTarget> Selected()
    {
        var value = Environment.GetEnvironmentVariable("DOKA_GRAPH_PROVIDER_TARGET");

        if (string.IsNullOrWhiteSpace(value))
        {
            // WHY: This portable contract assembly owns all primary engines, as the sibling provider
            // suites do. A full default inventory gives provider-only theories their real native data.
            // The native MySQL/MariaDB assembly independently retains MariaDB 12.3 as its Rider default.
            return s_primary;
        }

        var selected = new List<ProviderTarget>();

        foreach (var alias in value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (alias == "all")
            {
                selected.AddRange(s_primary);

                continue;
            }

            if (alias == "sqlserver")
            {
                selected.AddRange(s_sqlServer);

                continue;
            }

            selected.Add(Resolve(alias));
        }

        if (selected.Count == 0)
        {
            throw new InvalidOperationException("At least one native Graph provider target must be selected.");
        }

        return selected
            .DistinctBy(target => target.Alias)
            .ToArray();
    }
}
