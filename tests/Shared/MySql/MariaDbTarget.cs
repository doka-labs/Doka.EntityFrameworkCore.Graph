namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Resolves joint MySQL/MariaDB profiles from the repository's embedded pinned-image catalog.</summary>
internal sealed partial record MariaDbTarget(
    string Alias,
    string Version,
    string Image
)
{
    private static readonly ReadOnlyDictionary<string, MariaDbTarget> s_catalog =
        ReadCatalog();

    internal Version ServerVersion => System.Version.Parse(Version);
    internal bool IsMariaDb => Alias.StartsWith("mariadb", StringComparison.Ordinal);

    internal MySqlServerVersion NativeVersion => IsMariaDb
        ? MySqlServerVersion.MariaDb(ServerVersion)
        : MySqlServerVersion.MySql(ServerVersion);

    /// <summary>Resolves an explicit benchmark profile through the same pinned native image catalog.</summary>
    internal static MariaDbTarget Resolve(
        string alias
    ) => s_catalog.TryGetValue(alias, out var target)
        ? target
        : throw new InvalidOperationException("Unknown joint native database profile: " + alias);

    internal static IReadOnlyList<MariaDbTarget> Selected()
    {
        var selected = Environment.GetEnvironmentVariable("DOKA_GRAPH_TEST_TARGET");
        var alias = string.IsNullOrWhiteSpace(selected)
            ? "mariadb123"
            : selected
                .Trim()
                .ToLowerInvariant();

        if (alias == "all-mariadb")
        {
            return Array.AsReadOnly(
            [
                s_catalog["mariadb1011"], s_catalog["mariadb114"], s_catalog["mariadb118"], s_catalog["mariadb123"],
            ]);
        }

        if (alias is "all-mysql" or "all")
        {
            var mysql = new[] { s_catalog["mysql84"], s_catalog["mysql97"] };

            return alias == "all-mysql"
                ? Array.AsReadOnly(mysql)
                : Array.AsReadOnly(s_catalog.Values.ToArray());
        }

        if (!s_catalog.TryGetValue(alias, out var target))
        {
            throw new InvalidOperationException(
                "DOKA_GRAPH_TEST_TARGET must select mariadb1011, mariadb114, mariadb118, mariadb123, "
                + "mysql84, mysql97, all-mariadb, all-mysql or all.");
        }

        return Array.AsReadOnly([target]);
    }

    private static ReadOnlyDictionary<string, MariaDbTarget> ReadCatalog()
    {
        using var stream = typeof(MariaDbTarget).Assembly.GetManifestResourceStream("Doka.Graph.TestImages")
            ?? throw new InvalidOperationException("The embedded repository test-image catalog is missing.");

        using var reader = new StreamReader(stream);
        var manifest = reader.ReadToEnd();
        var targets = new Dictionary<string, MariaDbTarget>(StringComparer.Ordinal);

        foreach (var line in manifest.Split('\n'))
        {
            var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

            if (parts.Length == 0
                || parts[0]
                    .StartsWith('#'))
            {
                continue;
            }

            // WHY: The repository owns a FROM-only data catalog, not arbitrary Dockerfile execution.
            if (parts is not ["FROM", _, "AS", _])
            {
                throw new InvalidOperationException("The test-image catalog must contain only named FROM entries.");
            }

            var version = parts[3] switch
            {
                "mariadb1011" => "10.11.19",
                "mariadb114" => "11.4.13",
                "mariadb118" => "11.8.9",
                "mariadb123" => "12.3.3",
                "mysql84" => "8.4.13",
                "mysql97" => "9.7.4",
                _ => throw new InvalidOperationException("The joint test-image catalog contains an unknown alias."),
            };

            var pin = PinRegex()
                .Match(parts[1]);

            if (!pin.Success
                || pin.Groups["version"].Value != version
                || !targets.TryAdd(parts[3], new MariaDbTarget(parts[3], version, parts[1])))
            {
                throw new InvalidOperationException("A native catalog entry is duplicated or has an incorrect pin.");
            }
        }

        if (targets.Count != 6)
        {
            throw new InvalidOperationException("The catalog must declare four MariaDB and two MySQL profiles.");
        }

        return new ReadOnlyDictionary<string, MariaDbTarget>(targets);
    }

    [GeneratedRegex(@":(?<version>\d+\.\d+\.\d+)@sha256:[0-9a-f]{64}$", RegexOptions.CultureInvariant)]
    private static partial Regex PinRegex();
}
