namespace Doka.EntityFrameworkCore.Graph.Migrations.Tests;

/// <summary>Selects a bounded migration lane without changing other test processes' native catalogs.</summary>
public static class GraphMigrationTargets
{
    /// <summary>Gets the explicitly selected aliases, or the native suite's MariaDB-default selection.</summary>
    /// <returns>The selected aliases in discovery order with duplicates removed.</returns>
    public static IReadOnlyList<string> Selected()
    {
        var configured = Environment.GetEnvironmentVariable("DOKA_GRAPH_MIGRATION_TARGET");

        if (string.IsNullOrWhiteSpace(configured))
        {
            return NativeMigrationTarget
                .Selected()
                .Select(target => target.Alias)
                .Concat(["sqlite", "sqlite-memory", "postgres18"])
                .ToArray();
        }

        var targets = configured.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

        if (targets.Length is 0)
        {
            throw new InvalidOperationException("At least one Graph migration target must be selected.");
        }

        List<string> selected = [];

        foreach (var target in targets)
        {
            if (target == "all")
            {
                // WHY: Expand the full primary qualification matrix independently of another suite's selection.
                // The existing catalog still resolves every native alias and owns its image/version facts.
                selected.AddRange(
                [
                    "mariadb1011", "mariadb114", "mariadb118", "mariadb123", "mysql84", "mysql97",
                    "sqlite", "sqlite-memory", "postgres15", "postgres16", "postgres17", "postgres18", "postgres19",
                ]);

                continue;
            }

            selected.Add(target);
        }

        foreach (var target in selected)
        {
            if (IsMySql(target))
            {
                _ = NativeMigrationTarget.Resolve(target);
            }
            else
            {
                _ = PortableMigrationTarget.Resolve(target);
            }
        }

        return selected
            .Distinct(StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>Identifies the joint MySQL/MariaDB provider family from its catalog alias.</summary>
    /// <param name="target">The selected target alias.</param>
    /// <returns>Whether the native joint-provider fixture owns this target.</returns>
    public static bool IsMySql(
        string target
    ) => target.StartsWith("mariadb", StringComparison.Ordinal) || target.StartsWith("mysql", StringComparison.Ordinal);
}
