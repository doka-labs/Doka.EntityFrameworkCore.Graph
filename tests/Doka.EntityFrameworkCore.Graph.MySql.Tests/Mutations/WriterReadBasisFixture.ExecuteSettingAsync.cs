namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

internal sealed partial class WriterReadBasisFixture
{
    private static async Task ExecuteSettingAsync(
        WriterReadBasisContext context,
        string sql,
        CancellationToken cancellationToken
    )
    {
        await using var command = Command(context, sql);
        context.RecordNative(command, "nonquery");
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static string LockClause(
        WriterReadLock locking
    ) => locking switch
    {
        WriterReadLock.None => string.Empty,
        WriterReadLock.Share => " LOCK IN SHARE MODE",
        WriterReadLock.Update => " FOR UPDATE",
        _ => throw new ArgumentOutOfRangeException(nameof(locking)),
    };

    private static string IsolationSql(
        IsolationLevel isolation
    ) => isolation switch
    {
        IsolationLevel.ReadUncommitted => "READ UNCOMMITTED",
        IsolationLevel.ReadCommitted => "READ COMMITTED",
        IsolationLevel.RepeatableRead => "REPEATABLE READ",
        IsolationLevel.Serializable => "SERIALIZABLE",

        // WHY: This fixture emits only the four qualified native isolation levels, never ambient/snapshot modes.
        IsolationLevel.Unspecified or IsolationLevel.Chaos or IsolationLevel.Snapshot
            => throw new ArgumentOutOfRangeException(nameof(isolation)),
        _ => throw new ArgumentOutOfRangeException(nameof(isolation)),
    };

    private static IsolationLevel ParseIsolation(
        string value
    ) => value.ToUpperInvariant() switch
    {
        "READ-UNCOMMITTED" => IsolationLevel.ReadUncommitted,
        "READ-COMMITTED" => IsolationLevel.ReadCommitted,
        "REPEATABLE-READ" => IsolationLevel.RepeatableRead,
        "SERIALIZABLE" => IsolationLevel.Serializable,
        _ => throw new InvalidOperationException("The native session reported an unexpected isolation value."),
    };
}
