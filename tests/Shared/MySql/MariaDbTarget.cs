namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Resolves joint MySQL/MariaDB profiles from the repository's embedded pinned-image catalog.</summary>
internal sealed record MariaDbTarget(
    string Alias,
    string Version,
    string Image
)
{
    private static readonly ReadOnlyDictionary<string, MariaDbTarget> s_catalog =
        ReadCatalog();

    internal Version ServerVersion => System.Version.Parse(Version);
    internal bool IsMariaDb => Alias.StartsWith("mariadb", StringComparison.Ordinal);

    // WHY: MySQL 9.6.0 moved foreign key constraints and cascades to the SQL layer by default.
    // https://dev.mysql.com/doc/relnotes/mysql/9.6/en/news-9-6-0.html
    internal bool HasSqlLayerForeignKeys => !IsMariaDb && ServerVersion >= new Version(9, 6);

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

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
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

    /// <summary>Builds only native profiles from the broader shared image catalog.</summary>
    private static ReadOnlyDictionary<string, MariaDbTarget> ReadCatalog()
    {
        string[] aliases = ["mariadb1011", "mariadb114", "mariadb118", "mariadb123", "mysql84", "mysql97"];
        var targets = new Dictionary<string, MariaDbTarget>(StringComparer.Ordinal);

        foreach (var alias in aliases)
        {
            var image = GraphDatabaseImages.Resolve(alias);
            targets.Add(alias, new MariaDbTarget(alias, ReadServerVersion(alias, image), image));
        }

        return new ReadOnlyDictionary<string, MariaDbTarget>(targets);
    }

    /// <summary>Derives patch versions while preserving each stage's engine and version line.</summary>
    private static string ReadServerVersion(
        string alias,
        string image
    )
    {
        var prefix = alias.StartsWith("mariadb", StringComparison.Ordinal)
            ? "mariadb:"
            : "mysql:";

        if (!image.StartsWith(prefix, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("A native image stage names another database engine.");
        }

        var version = image[prefix.Length..image.IndexOf('@')];

        if (!System.Version.TryParse(version, out var parsed)
            || parsed.Build < 0
            || parsed.Revision >= 0)
        {
            throw new InvalidOperationException("A native image stage requires a three-part server version.");
        }

        var versionAlias = prefix[..^1]
            + parsed.Major.ToString(CultureInfo.InvariantCulture)
            + parsed.Minor.ToString(CultureInfo.InvariantCulture);

        if (!StringComparer.Ordinal.Equals(alias, versionAlias))
        {
            throw new InvalidOperationException("A native image stage does not match its server version line.");
        }

        return version;
    }
}
