namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Builds engine-valid test probes without inventing native activity or a Graph command receipt.</summary>
internal static class GraphNativeTransactionOracle
{
    /// <summary>Targets the exact private marker belonging to the currently owned Graph lease.</summary>
    internal static string HealthSql(
        MySqlGraphSessionLease lease
    )
    {
        if (IsMariaDb(lease.NativeConnection))
        {
            return "SELECT @@in_transaction, DATABASE()";
        }

        var marker = $$"""`{{lease.NativeHealthSavepoint}}`""";

        // WHY: Exact command matching must retain the native health probe's line breaks;
        // a broader SQL match could admit unrelated source reads or effects in protection tests.
        return $$"""
            SAVEPOINT {{marker}}; RELEASE SAVEPOINT {{marker}}; SELECT CASE WHEN @@autocommit = 1 THEN TRUE
             ELSE NULL END, DATABASE()
            """;
    }

    /// <summary>Independently verifies the already active Host using a test-owned native marker.</summary>
    internal static string ActiveSql(
        DbConnection connection
    )
    {
        if (IsMariaDb(connection))
        {
            return "SELECT @@in_transaction";
        }

        // WHY: MySQL has no in_transaction variable. An actual successful private release under
        // autocommit=1 verifies the Host transaction without trusting its unchanged EF wrapper.
        var marker = $$"""
            `doka_test_activity_{{Guid
                .NewGuid()
                .ToString("N")}}`
            """;

        return $$"""
            SAVEPOINT {{marker}}; RELEASE SAVEPOINT {{marker}};
            SELECT CASE WHEN @@autocommit = 1 THEN 1 ELSE NULL END
            """;
    }

    private static bool IsMariaDb(
        DbConnection connection
    ) => connection.ServerVersion.Contains("MariaDB", StringComparison.OrdinalIgnoreCase);
}
