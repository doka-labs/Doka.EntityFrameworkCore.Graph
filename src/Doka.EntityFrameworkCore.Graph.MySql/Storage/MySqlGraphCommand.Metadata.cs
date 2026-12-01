namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal static partial class MySqlGraphCommand
{
    /// <summary>Captures the original native reader only for the sealed locking-table producer.</summary>
    internal static ValueTask<(RelationalDataReader Reader, MySqlDataReader? NativeReader)> ReadProtectionAsync(
        MySqlGraphSessionLease lease,
        GraphExecutionScope execution,
        string sql,
        IReadOnlyList<MySqlGraphParameter> parameters,
        CancellationToken cancellationToken
    ) => ReadSealedAsync(lease, execution, sql, parameters, true, cancellationToken);

    /// <summary>Transfers native cleanup ownership before retaining this typed producer's successful inputs.</summary>
    internal static ValueTask<(RelationalDataReader Reader, MySqlDataReader? NativeReader)> ReadProtectionAsync(
        MySqlGraphSessionLease lease,
        GraphExecutionScope execution,
        string sql,
        IReadOnlyList<MySqlGraphParameter> parameters,
        MySqlGraphNativeProtectionRead actualRead,
        CancellationToken cancellationToken
    ) => ReadSealedAsync(
        lease,
        execution,
        sql,
        parameters,
        true,
        cancellationToken,
        actualRead);

    /// <summary>Preserves the original driver catalog result and the Host's returned cleanup owner.</summary>
    internal static ValueTask<(RelationalDataReader Reader, MySqlDataReader? NativeReader)> ReadNativeMetadataAsync(
        MySqlGraphSession session,
        string sql,
        IReadOnlyList<MySqlGraphParameter> parameters,
        CancellationToken cancellationToken,
        Action<MySqlGraphNativeCommandFailure>? failed = null
    )
    {
        session.Validate(cancellationToken);

        return ReadNativeMetadataAsync(
            session.ReadScope.Lease,
            session.Execution,
            sql,
            parameters,
            cancellationToken,
            failed);
    }

    /// <summary>Opts only an authoritative catalog producer into the existing native reader observation.</summary>
    internal static ValueTask<(RelationalDataReader Reader, MySqlDataReader? NativeReader)> ReadNativeMetadataAsync(
        MySqlGraphSessionLease lease,
        GraphExecutionScope execution,
        string sql,
        IReadOnlyList<MySqlGraphParameter> parameters,
        CancellationToken cancellationToken,
        Action<MySqlGraphNativeCommandFailure>? failed = null
    ) => ReadSealedAsync(
        lease,
        execution,
        sql,
        parameters,
        false,
        cancellationToken,
        failed: failed);

    /// <summary>Observes native health metadata during cleanup without using the forward execution clock.</summary>
    internal static ValueTask<(RelationalDataReader Reader, MySqlDataReader? NativeReader)>
        ReadNativeMetadataCleanupAsync(
            MySqlGraphSessionLease lease,
            string sql,
            CancellationToken cleanupCancellationToken,
            Action<MySqlGraphNativeCommandFailure>? failed = null
        ) => ReadSealedAsync(
        lease,
        null,
        sql,
        [],
        false,
        cleanupCancellationToken,
        cleanup: true,
        failed: failed);
}
