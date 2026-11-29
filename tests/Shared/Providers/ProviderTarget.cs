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
        new("postgres15", GraphDatabaseImages.Resolve("postgres15"), 15),
        new("postgres16", GraphDatabaseImages.Resolve("postgres16"), 16),
        new("postgres17", GraphDatabaseImages.Resolve("postgres17"), 17),
        new("postgres18", GraphDatabaseImages.Resolve("postgres18"), 18),
        new("postgres19", GraphDatabaseImages.Resolve("postgres19"), 19),
    ];

    private static readonly ProviderTarget[] s_sqlServer =
    [
        new(
            "sqlserver2019-db150-ef150",
            GraphDatabaseImages.Resolve("sqlserver2019"),
            15,
            150,
            150),
        new(
            "sqlserver2022-db150-ef150",
            GraphDatabaseImages.Resolve("sqlserver2022"),
            16,
            150,
            150),
        new(
            "sqlserver2022-db160-ef150",
            GraphDatabaseImages.Resolve("sqlserver2022"),
            16,
            160,
            150),
        new(
            "sqlserver2022-db160-ef160",
            GraphDatabaseImages.Resolve("sqlserver2022"),
            16,
            160,
            160),
        new(
            "sqlserver2025-db150-ef150",
            GraphDatabaseImages.Resolve("sqlserver2025"),
            17,
            150,
            150),
        new(
            "sqlserver2025-db160-ef150",
            GraphDatabaseImages.Resolve("sqlserver2025"),
            17,
            160,
            150),
        new(
            "sqlserver2025-db160-ef160",
            GraphDatabaseImages.Resolve("sqlserver2025"),
            17,
            160,
            160),
        new(
            "sqlserver2025-db170-ef150",
            GraphDatabaseImages.Resolve("sqlserver2025"),
            17,
            170,
            150),
        new(
            "sqlserver2025-db170-ef160",
            GraphDatabaseImages.Resolve("sqlserver2025"),
            17,
            170,
            160),
        new(
            "sqlserver2025-db170-ef170",
            GraphDatabaseImages.Resolve("sqlserver2025"),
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
