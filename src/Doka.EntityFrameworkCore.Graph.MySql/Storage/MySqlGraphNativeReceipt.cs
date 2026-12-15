namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Holds a sealed native observation through receipt validation and reader disposal.</summary>
internal static class MySqlGraphNativeReceipt
{
    /// <summary>Reads a projection receipt and, when requested, a bounded second result on the same reader.</summary>
    internal static Task<MySqlGraphPairProjection?> ReadProjectionAsync(
        MySqlGraphMutationScope frame,
        string sql,
        IReadOnlyList<MySqlGraphParameter> parameters,
        bool inline,
        CancellationToken cancellationToken
    ) => ReadAsync(
        frame,
        sql,
        static row => new MySqlGraphPairProjection(checked((int)row.GetInt64(0)), row.GetInt32(1)),
        parameters,
        2,
        inline,
        cancellationToken);

    // WHY: Task<T>, not ValueTask<T>: every call sends a command and waits for the server, and a suspending call
    // allocates 96 B as Task<T> against 104 B as ValueTask<T> (.NET 10.0.15, Release, 200,000 calls).
    /// <summary>Reads one validated scalar row and an optional inline projection on a reserved reader.</summary>
    internal static async Task<T?> ReadAsync<T>(
        MySqlGraphMutationScope frame,
        string sql,
        Func<MySqlDataReader, T> read,
        IReadOnlyList<MySqlGraphParameter>? parameters,
        int expectedColumns,
        bool inline,
        CancellationToken cancellationToken
    )
    {
        if (parameters is not null)
        {
            // WHY: Prove the write boundary before reserving the scalar reader. Its reservation
            // excludes further effects, including reentrant commands during disposal.
            frame.RequireEffectBoundary();
        }

        using var observation = frame.BeginNativeScalarObservation(cancellationToken);
        RelationalDataReader? reader = null;
        Exception? failure = null;
        T? value = default;

        try
        {
            // WHY: Admission reads immutable catalog text. The write phase must also bind typed
            // graph keys and operation values once, under the active effect boundary.
            var result = parameters is null
                ? await MySqlGraphCommand
                    .ReadNativeMetadataAsync(frame.Lease, frame.Execution, sql, [], cancellationToken)
                    .ConfigureAwait(false)
                : await MySqlGraphCommand
                    .ReadProtectionAsync(frame.Lease, frame.Execution, sql, parameters, cancellationToken)
                    .ConfigureAwait(false);

            reader = result.Reader;
            if (result.NativeReader is not { } native
                || !await native
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false)
                || native.FieldCount != expectedColumns)
            {
                throw Invalid("No native qualification result was available.");
            }

            value = read(native);
            if (await native
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                throw Invalid("The native proof returned multiple rows.");
            }

            if (inline
                && value is MySqlGraphPairProjection
                {
                    Count: > 0 and <= MySqlGraphPairProjection.InlineLimit,
                } projection)
            {
                await projection
                    .ReadAsync(native, cancellationToken)
                    .ConfigureAwait(false);
            }

            if (await native
                .NextResultAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                throw Invalid("The native proof returned an unexpected result.");
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        GraphReadCleanup.Throw(
            await GraphReadCleanup
                .CaptureAsync(reader, failure)
                .ConfigureAwait(false));

        frame.Validate(cancellationToken);

        return value;
    }

    private static GraphMutationRejectedException Invalid(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);
}
