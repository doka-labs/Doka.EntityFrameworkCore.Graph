namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal static partial class MySqlGraphCommand
{
    /// <summary>Captures a genuine native scalar reader with once-bound mapped input parameters.</summary>
    internal static ValueTask<(RelationalDataReader Reader, MySqlDataReader? NativeReader)> ReadMappedNativeAsync(
        MySqlGraphMutationScope frame,
        string sql,
        IReadOnlyList<MySqlGraphParameter> inputs,
        CancellationToken cancellationToken
    )
    {
        frame.Validate(cancellationToken);
        frame.RequireEffectBoundary();

        return ReadSealedAsync(frame.Lease, frame.Execution, sql, inputs, true, cancellationToken);
    }

    /// <summary>Copies a closed EF scalar projection with its actual native parameter envelope.</summary>
    internal static async ValueTask<long> ExecuteBulkInputAsync(
        MySqlGraphMutationScope frame,
        MySqlGraphTemporaryWorkspace.Table table,
        GraphBinding binding,
        string columns,
        string names,
        DbCommand prepared,
        CancellationToken cancellationToken
    )
    {
        frame.Validate(cancellationToken);
        table.RequireColumns(frame, binding, columns);
        frame.RequireEffectBoundary();

        if (prepared is not MySqlCommand { CommandType: CommandType.Text } native
            || !ReferenceEquals(native.Connection, frame.Lease.NativeConnection)
            || !ReferenceEquals(native.Transaction, frame.Lease.NativeTransaction))
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.QualificationUndetermined,
                "The projected bulk source did not prepare its exact current native command.");
        }

        var inputs = new MySqlGraphNativeParameter[native.Parameters.Count];
        var builder = frame
            .Lease
            .Context
            .GetService<IRelationalCommandBuilderFactory>()
            .Create();

        for (var index = 0; index < inputs.Length; index++)
        {
            var parameter = native.Parameters[index];

            if (parameter.Direction is not ParameterDirection.Input
                || !MySqlGraphNativeParameter.Supports(parameter.Value))
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.QualificationUndetermined,
                    "The projected bulk source requires immutable native scalar inputs.");
            }

            inputs[index] = MySqlGraphNativeParameter.CaptureNative(parameter);
            builder.AddRawParameter(
                "bulk" + index.ToString(CultureInfo.InvariantCulture),
                inputs[index]
                    .CreateNativeParameter());
        }

        var sql = $$"""INSERT INTO {{table.Address}} ({{names}}) {{native.CommandText}}""";
        var command = builder
            .Append(sql)
            .Build();

        frame.Validate(cancellationToken);
        table.RequireColumns(frame, binding, columns);
        frame.Lease.MutationBoundary?.RecordPossibleEffect();
        await CompleteBulkInputCopyAsync(frame, command, sql, inputs, cancellationToken)
            .ConfigureAwait(false);

        frame.Validate(cancellationToken);
        table.RequireColumns(frame, binding, columns);

        return await CountBulkInputAsync(frame, table, binding, columns, cancellationToken)
            .ConfigureAwait(false);
    }

    private static async Task CompleteBulkInputCopyAsync(
        MySqlGraphMutationScope frame,
        IRelationalCommand command,
        string sql,
        MySqlGraphNativeParameter[] inputs,
        CancellationToken cancellationToken
    )
    {
        using var origin = frame.Lease.BeginNativeWorkspaceExecution(false, sql, inputs);
        var values = new RelationalCommandParameterObject(
            frame.Lease.Connection,
            null,
            null,
            frame.Lease.Context,
            frame.Lease.CommandDiagnostics,
            CommandSource.Unknown);

        using var observation = ObserveDispatch(frame.Lease, false);
        RelationalDataReader? reader = null;
        Exception? failure = null;

        try
        {
            reader = await ExecuteReaderAsync(frame.Lease, command, values, cancellationToken)
                .ConfigureAwait(false);

            var native = origin.SuccessfulNativeReader(reader.DbCommand, reader.DbDataReader)
                ?? throw new GraphMutationRejectedException(
                    GraphMutationRejectionReason.StateInvariantViolation,
                    "The native input copy has no genuine nonsuppressed reader completion.");

            // WHY: ExecuteNonQuery and RecordsAffected narrow large native copies to Int32.
            // Drain the genuine INSERT completion, then count the owned native relation as Int64.
            if (await native
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false)
                || await native
                    .NextResultAsync(cancellationToken)
                    .ConfigureAwait(false))
            {
                throw new GraphMutationRejectedException(
                    GraphMutationRejectionReason.StateInvariantViolation,
                    "The native input copy returned an unexpected result instead of completing.");
            }

            frame.Validate(cancellationToken);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await MySqlGraphMutationCleanup
            .DisposeAsync(frame.Boundary, reader, failure)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(failure);
    }

    private static async ValueTask<long> CountBulkInputAsync(
        MySqlGraphMutationScope frame,
        MySqlGraphTemporaryWorkspace.Table table,
        GraphBinding binding,
        string columns,
        CancellationToken cancellationToken
    )
    {
        RelationalDataReader? reader = null;
        Exception? failure = null;
        long count = 0;

        try
        {
            table.RequireColumns(frame, binding, columns);
            var actual = await ReadMappedNativeAsync(
                    frame,
                    $$"""SELECT COUNT(*) FROM {{table.Address}}""",
                    [],
                    cancellationToken)
                .ConfigureAwait(false);

            reader = actual.Reader;
            var native = actual.NativeReader
                ?? throw new GraphMutationRejectedException(
                    GraphMutationRejectionReason.StateInvariantViolation,
                    "The native input count has no genuine nonsuppressed scalar reader.");

            if (!await native
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                throw new GraphMutationRejectedException(
                    GraphMutationRejectionReason.StateInvariantViolation,
                    "The native input count did not return its actual scalar value.");
            }

            count = native.GetInt64(0);

            if (count < 0
                || await native
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false)
                || await native
                    .NextResultAsync(cancellationToken)
                    .ConfigureAwait(false))
            {
                throw new GraphMutationRejectedException(
                    GraphMutationRejectionReason.StateInvariantViolation,
                    "The native input count did not return exactly one nonnegative Int64 value.");
            }

            frame.Validate(cancellationToken);
            table.RequireColumns(frame, binding, columns);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await MySqlGraphMutationCleanup
            .DisposeAsync(frame.Boundary, reader, failure)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(failure);

        return count;
    }
}
