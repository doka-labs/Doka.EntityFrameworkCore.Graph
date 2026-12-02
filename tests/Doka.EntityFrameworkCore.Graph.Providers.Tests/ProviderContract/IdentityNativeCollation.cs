namespace Doka.Graph.Providers.Tests;

internal static class IdentityNativeCollation
{
    // WHY: These are explicit native comparison profiles. The SQL Server name describes
    // its Unicode binary comparison and does not select a Latin1 storage encoding.
    internal static string For(
        string? provider
    ) => provider switch
    {
        "Microsoft.EntityFrameworkCore.Sqlite" => "NOCASE",
        "Npgsql.EntityFrameworkCore.PostgreSQL" => "C",
        "Microsoft.EntityFrameworkCore.SqlServer" => "Latin1_General_100_BIN2",
        _ => throw new InvalidOperationException("The identity contract needs an actual selected native provider."),
    };
}
