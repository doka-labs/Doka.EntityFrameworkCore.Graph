namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Derives native feature baselines from the operation's server-reported version.</summary>
/// <remarks>These feature minima are independent of the separately executed qualification-image matrix.</remarks>
internal readonly struct MySqlGraphServerCapabilities
{
    private readonly Version? _version;

    private MySqlGraphServerCapabilities(
        bool isMariaDb,
        Version? version
    )
    {
        IsMariaDb = isMariaDb;
        _version = version;
    }

    /// <summary>Gets the server-reported MariaDB family, including its documented compatibility prefix.</summary>
    internal bool IsMariaDb { get; }

    /// <summary>Gets whether the server meets the provider's native SQL and catalog baseline.</summary>
    internal bool HasSupportedBaseline => _version is { } version
        && (IsMariaDb
            ? version is { Major: > 10 } or { Major: 10, Minor: >= 11 }
            : version is { Major: > 8 } or { Major: 8, Minor: >= 4 });

    /// <summary>Gets whether recursive truncation has the diagnostics required for an exact result.</summary>
    internal bool HasCompleteRecursiveDiagnostics => HasSupportedBaseline
        && (!IsMariaDb
            || _version is
                { Major: > 11 }
                or { Major: 11, Minor: > 0 }
                or { Major: 11, Minor: 0, Build: >= 3 }
                or { Major: 10, Minor: > 11 }
                or { Major: 10, Minor: 11, Build: >= 5 });

    /// <summary>Gets whether TABLES exposes a temporary-status column, not complete shadow detection.</summary>
    /// <remarks>
    /// MariaDB TABLES includes session temporary tables from 11.2; older MariaDB retains this column
    /// without that inventory. MySQL TABLES excludes temporary tables. The Host mapping obligation remains.
    /// </remarks>
    internal bool HasTemporaryStatusColumn => HasSupportedBaseline && IsMariaDb;

    /// <summary>Gets the family supporting qualified native input dictionaries after scalar/schema checks.</summary>
    /// <remarks>
    /// MySQL retains original-parameter comparison; a family baseline never replaces native field checks.
    /// </remarks>
    internal bool SupportsNativeInputDictionary => HasSupportedBaseline && IsMariaDb;

    /// <summary>Gets whether foreign key checks and cascades default to the SQL layer instead of InnoDB.</summary>
    /// <remarks>The server option <c>innodb_native_foreign_keys</c> decides the actual handling.</remarks>

    // WHY: MySQL 9.6.0 moved foreign key constraints and cascade operations from InnoDB to the SQL layer; the
    // startup-only option innodb_native_foreign_keys restores InnoDB handling. MariaDB is not affected.
    // https://dev.mysql.com/doc/relnotes/mysql/9.6/en/news-9-6-0.html
    // https://dev.mysql.com/doc/refman/9.7/en/create-table-foreign-keys.html
    internal bool HasSqlLayerForeignKeys => HasSupportedBaseline
        && !IsMariaDb
        && _version is { Major: > 9 } or { Major: 9, Minor: >= 6 };

    /// <summary>Parses server identity once without selecting behavior from a catalog of test-image versions.</summary>
    internal static MySqlGraphServerCapabilities FromVersion(
        string versionText
    )
    {
        ArgumentNullException.ThrowIfNull(versionText);
        var mariaDb = versionText.Contains("MariaDB", StringComparison.OrdinalIgnoreCase);
        var text = versionText.AsSpan();

        if (mariaDb && text.StartsWith("5.5.5-", StringComparison.Ordinal))
        {
            // WHY: MariaDB 10 handshake strings can carry this documented replication prefix.
            // Only that exact vendor prefix is skipped; arbitrary numeric suffixes are not versions.
            text = text[6..];
        }

        var suffix = text.IndexOfAny('-', '+');

        if (suffix >= 0)
        {
            text = text[..suffix];
        }

        _ = Version.TryParse(text, out var version);

        return new MySqlGraphServerCapabilities(mariaDb, version);
    }
}
