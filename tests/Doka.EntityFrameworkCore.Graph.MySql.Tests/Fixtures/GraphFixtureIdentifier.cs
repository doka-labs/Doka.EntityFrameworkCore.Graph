namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Creates isolated fixture accounts within the shared MySQL/MariaDB identifier limit.</summary>
internal static class GraphFixtureIdentifier
{
    /// <summary>Retains the fixture purpose and a random suffix within MySQL's 32-character account limit.</summary>
    internal static string AccountName(
        string purpose
    )
    {
        var prefix = "dg_" + purpose + "_";

        if (prefix.Length > 16)
        {
            throw new ArgumentOutOfRangeException(nameof(purpose), "Account purposes must leave 16 random characters.");
        }

        // WHY: MariaDB accepts longer accounts, but these same native permission cases also run on MySQL.
        return string.Concat(
            prefix,
            Guid
                .NewGuid()
                .ToString("N")
                .AsSpan(0, 32 - prefix.Length));
    }
}
