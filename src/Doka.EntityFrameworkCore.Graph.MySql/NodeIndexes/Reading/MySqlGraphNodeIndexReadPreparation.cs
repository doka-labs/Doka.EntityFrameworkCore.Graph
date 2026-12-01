namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Preserves binary GUID parameters on actual index reads after the original Host callbacks settle.</summary>
internal static class MySqlGraphNodeIndexReadPreparation
{
    /// <summary>Settles the original Host decision before preparing an unsuppressed native reader.</summary>
    internal static ValueTask<InterceptionResult<DbDataReader>> AfterCallbacksAsync(
        MySqlGraphSessionLease lease,
        DbCommand command,
        ValueTask<InterceptionResult<DbDataReader>> pending,
        CancellationToken cancellationToken
    )
    {
        if (!pending.IsCompletedSuccessfully)
        {
            return AwaitCallbacksAsync(lease, command, pending, cancellationToken);
        }

        var result = pending.Result;

        return result.HasResult || !HasGuid(command)
            ? ValueTask.FromResult(result)
            : PrepareAsync(lease, command, result, cancellationToken);
    }

    /// <summary>Prepares the synchronous reader while retaining the stored operation cancellation contract.</summary>
    internal static void Prepare(
        MySqlGraphSessionLease lease,
        DbCommand command
    )
    {
        if (!HasGuid(command))
        {
            return;
        }

        var native = RequireOriginal(lease, command, CancellationToken.None);
        native.Prepare();
        RequirePrepared(lease, native, CancellationToken.None);
    }

    private static async ValueTask<InterceptionResult<DbDataReader>> AwaitCallbacksAsync(
        MySqlGraphSessionLease lease,
        DbCommand command,
        ValueTask<InterceptionResult<DbDataReader>> pending,
        CancellationToken cancellationToken
    )
    {
        var result = await pending.ConfigureAwait(false);

        return await AfterCallbacksAsync(lease, command, ValueTask.FromResult(result), cancellationToken)
            .ConfigureAwait(false);
    }

    private static async ValueTask<InterceptionResult<DbDataReader>> PrepareAsync(
        MySqlGraphSessionLease lease,
        DbCommand command,
        InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken
    )
    {
        var native = RequireOriginal(lease, command, cancellationToken);
        await native
            .PrepareAsync(cancellationToken)
            .ConfigureAwait(false);

        RequirePrepared(lease, native, cancellationToken);

        return result;
    }

    private static MySqlCommand RequireOriginal(
        MySqlGraphSessionLease lease,
        DbCommand command,
        CancellationToken cancellationToken
    )
    {
        lease.NodeIndexReadExecution.Checkpoint(cancellationToken);
        lease.ValidateNativeTransaction();

        if (!lease.HasNodeIndexReadScope
            || command is not MySqlCommand native
            || !ReferenceEquals(native.Connection, lease.NativeConnection)
            || !ReferenceEquals(native.Transaction, lease.NativeTransaction))
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.SessionChanged,
                "The index reader command changed its original native lease or transaction.");
        }

        return native;
    }

    private static void RequirePrepared(
        MySqlGraphSessionLease lease,
        MySqlCommand command,
        CancellationToken cancellationToken
    )
    {
        _ = RequireOriginal(lease, command, cancellationToken);

        if (!command.IsPrepared)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.UnsupportedCombination,
                "The actual native index reader must permit prepared binary GUID parameters.");
        }
    }

    private static bool HasGuid(
        DbCommand command
    )
    {
        // WHY: Prepared binary transport retains exact GUID bytes without embedding identities in SQL/cache keys.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < command.Parameters.Count; index++)
        {
            var parameter = command.Parameters[index];

            if (parameter.Value is Guid
                || parameter.DbType is DbType.Guid)
            {
                return true;
            }
        }

        return false;
    }
}
