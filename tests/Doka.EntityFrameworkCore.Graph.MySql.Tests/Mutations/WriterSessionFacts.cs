namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Records session variables and client/native identities without querying an InnoDB data table.</summary>
internal sealed record WriterSessionFacts(
    string Version,
    string SessionIsolation,
    bool Autocommit,
    bool SnapshotIsolation,
    string OptimizerSwitch,
    bool InTransaction,
    long ConnectionId,
    DbContextId ContextRental,
    DbConnection Connection,
    Guid? TransactionId,
    DbTransaction? NativeTransaction,
    int TrackedEntries
)
{
    /// <summary>Gets whether the observed native version supports the MariaDB strict-snapshot option.</summary>
    internal bool IsMariaDb => Version.Contains("MariaDB", StringComparison.OrdinalIgnoreCase);
}
