namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal static partial class MySqlGraphCommand
{
    /// <summary>Consumes a closed ordinary query's genuine prepared inputs before native source execution.</summary>
    internal static async ValueTask<(RelationalDataReader Reader, MySqlDataReader? NativeReader)>
        ReadOrdinarySourceAsync(
            MySqlGraphDirectQuery query,
            CancellationToken cancellationToken
        )
    {
        DbCommand? prepared = null;
        Exception? failure = null;

        try
        {
            var facts = await query
                .Frame
                .GetRuntimeFactsAsync(cancellationToken)
                .ConfigureAwait(false);

            query.Frame.Validate(cancellationToken);
            query.RequireDependency();
            query.RequireSourceColumns();
            prepared = query.CreateDbCommand(facts.IsMariaDb);
            query.RequireDependency();
            query.RequireSourceColumns();
            query.Frame.Validate(cancellationToken);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        return await ReadPreparedOrdinaryAsync(query.Frame, prepared, query, failure, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Executes only the closed native operational-sequence witness of a genuine point relation.</summary>
    internal static async ValueTask<(RelationalDataReader Reader, MySqlDataReader? NativeReader)>
        ReadOrdinaryPointsAsync(
            MySqlGraphDirectQuery.PointRelation relation,
            CancellationToken cancellationToken
        )
    {
        DbCommand? prepared = null;
        Exception? failure = null;

        try
        {
            relation.Frame.Validate(cancellationToken);
            relation.RequireCurrent();
            prepared = relation.CreateValidationCommand();
            relation.RequireCurrent();
            relation.Frame.Validate(cancellationToken);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        return await ReadPreparedOrdinaryAsync(relation.Frame, prepared, null, failure, cancellationToken, relation)
            .ConfigureAwait(false);
    }

    private static async ValueTask<(RelationalDataReader Reader, MySqlDataReader? NativeReader)>
        ReadPreparedOrdinaryAsync(
            MySqlGraphMutationScope frame,
            DbCommand? prepared,
            MySqlGraphDirectQuery? preparationOwner,
            Exception? failure,
            CancellationToken cancellationToken,
            MySqlGraphDirectQuery.PointRelation? pointOwner = null
        )
    {
        IRelationalCommand? command = null;
        MySqlGraphNativeParameter[]? inputs = null;
        string? sql = null;
        var timeout = 0;

        if (failure is null)
        {
            try
            {
                preparationOwner?.RequireDependency();
                preparationOwner?.RequireSourceColumns();
                pointOwner?.RequireCurrent();
                frame.Validate(cancellationToken);

                (command, inputs, sql, timeout) = CaptureOrdinary(frame, prepared);

                frame.Validate(cancellationToken);
                preparationOwner?.RequireDependency();
                preparationOwner?.RequireSourceColumns();
                pointOwner?.RequireCurrent();
            }
            catch (Exception primary)
            {
                failure = primary;
            }
        }

        failure = await MySqlGraphMutationCleanup
            .DisposeAsync(frame.Boundary, prepared, failure)
            .ConfigureAwait(false);

        var ownerCleanup = GraphReadCleanup.Capture(preparationOwner, null);

        if (ownerCleanup is not null)
        {
            failure = MySqlGraphMutationCleanup.Append(frame.Boundary, failure, ownerCleanup);
        }

        GraphReadCleanup.Throw(failure);
        frame.Validate(cancellationToken);
        preparationOwner?.RequireDependency();
        preparationOwner?.RequireSourceColumns();
        pointOwner?.RequireCurrent();

        if (command is null
            || inputs is null
            || sql is null)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.QualificationUndetermined,
                "The ordinary source has no closed prepared native envelope.");
        }

        using var executionOrigin = frame.Lease.BeginNativeOrdinaryRead(
            sql,
            timeout,
            inputs,
            preparationOwner,
            pointOwner);

        var values = new RelationalCommandParameterObject(
            frame.Lease.Connection,
            null,
            null,
            frame.Lease.Context,
            frame.Lease.CommandDiagnostics,
            CommandSource.LinqQuery);

        using var observation = ObserveDispatch(frame.Lease, false);
        var reader = await ExecuteReaderAsync(frame.Lease, command, values, cancellationToken)
            .ConfigureAwait(false);

        var original = executionOrigin.SuccessfulNativeReader(reader.DbCommand, reader.DbDataReader);

        return (reader, original);
    }

    private static async ValueTask<(RelationalDataReader Reader, MySqlDataReader? NativeReader)> ReadSealedAsync(
        MySqlGraphSessionLease lease,
        GraphExecutionScope? execution,
        string sql,
        IReadOnlyList<MySqlGraphParameter> parameters,
        bool protection,
        CancellationToken cancellationToken,
        MySqlGraphNativeProtectionRead? actualRead = null,
        bool cleanup = false,
        Action<MySqlGraphNativeCommandFailure>? failed = null
    )
    {
        if (cleanup)
        {
            cancellationToken.ThrowIfCancellationRequested();
        }
        else
        {
            (execution ?? throw new InvalidOperationException("Forward metadata requires its execution clock."))
                .Checkpoint(cancellationToken);
        }

        lease.ValidateNativeTransaction();
        var builder = lease
            .Context
            .GetService<IRelationalCommandBuilderFactory>()
            .Create();

        var sealedParameters = SealParameters(lease, parameters, protection, builder);

        using var executionOrigin = protection
            ? lease.BeginCommandExecution(protectionSql: sql, protectionParameters: sealedParameters)
            : lease.BeginNativeMetadataRead(sql, sealedParameters, cleanup);

        var command = builder
            .Append(sql)
            .Build();

        var values = new RelationalCommandParameterObject(
            lease.Connection,
            null,
            null,
            lease.Context,
            lease.CommandDiagnostics,
            CommandSource.Unknown);

        using var observation = ObserveDispatch(lease, cleanup);
        RelationalDataReader reader;

        try
        {
            reader = await ExecuteReaderAsync(lease, command, values, cancellationToken)
                .ConfigureAwait(false);
        }
        catch
        {
            if (executionOrigin.OriginalMetadataFailure() is { } original)
            {
                failed?.Invoke(original);
            }

            throw;
        }

        var nativeReader = executionOrigin.SuccessfulNativeReader(reader.DbCommand, reader.DbDataReader);
        actualRead?.AttachNativeReader(reader, nativeReader);

        if (nativeReader is not null)
        {
            actualRead?.CaptureNativePrefix(executionOrigin, reader.DbCommand, reader.DbDataReader);
        }

        return (reader, nativeReader);
    }

    /// <summary>Takes over the exact prepared native command text, timeout and immutable scalar inputs.</summary>
    private static (IRelationalCommand Command, MySqlGraphNativeParameter[] Inputs, string Sql, int Timeout)
        CaptureOrdinary(
            MySqlGraphMutationScope frame,
            DbCommand? prepared
        )
    {
        if (prepared is not MySqlCommand { CommandType: CommandType.Text } native
            || !ReferenceEquals(native.Connection, frame.Lease.NativeConnection)
            || !ReferenceEquals(native.Transaction, frame.Lease.NativeTransaction))
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.QualificationUndetermined,
                "The ordinary query did not prepare its exact current native command.");
        }

        var sql = native.CommandText;
        var timeout = native.CommandTimeout;
        var inputs = native.Parameters.Count == 0
            ? []
            : new MySqlGraphNativeParameter[native.Parameters.Count];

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
                    "The ordinary query requires its actual immutable native scalar inputs.");
            }

            inputs[index] = MySqlGraphNativeParameter.CaptureNative(parameter);
            builder.AddRawParameter(
                "ordinary" + index.ToString(CultureInfo.InvariantCulture),
                inputs[index]
                    .CreateNativeParameter());
        }

        var command = builder
            .Append(sql)
            .Build();

        return (command, inputs, sql, timeout);
    }

    /// <summary>Binds each parameter once through its mapping and seals its immutable native input.</summary>
    private static MySqlGraphNativeParameter[] SealParameters(
        MySqlGraphSessionLease lease,
        IReadOnlyList<MySqlGraphParameter> parameters,
        bool protection,
        IRelationalCommandBuilder builder
    )
    {
        var sealedParameters = parameters.Count == 0
            ? Array.Empty<MySqlGraphNativeParameter>()
            : new MySqlGraphNativeParameter[parameters.Count];

        // WHY: MySqlCommand.DisposeAsync calls synchronous Dispose and returns a completed ValueTask.
        // Synchronous disposal performs the same cleanup without an asynchronous state transition.
        // ReSharper disable once UseAwaitUsing
        using var binding = lease.NativeConnection.CreateCommand();

        for (var index = 0; index < parameters.Count; index++)
        {
            var parameter = parameters[index];
            var actual = protection
                ? BindNativeParameter(binding, parameter)
                : parameter.Mapping.CreateParameter(
                    binding,
                    $$"""@{{parameter.Name}}""",
                    parameter.Value,
                    parameter.IsNullable);

            if (actual is not MySqlParameter { Direction: ParameterDirection.Input } native
                || !MySqlGraphNativeParameter.Supports(native.Value)
                || (!protection && native.Value is not (null or DBNull or string)))
            {
                if (protection)
                {
                    throw new GraphMutationRejectedException(
                        GraphMutationRejectionReason.StateInvariantViolation,
                        "The protection read requires its actual qualified native scalar parameters.");
                }

                throw new GraphQueryException(
                    GraphQueryFailureReason.QualificationUndetermined,
                    "The authoritative catalog requires its actual native immutable text parameters.");
            }

            if (parameter.Value is NativeValue)
            {
                sealedParameters[index] = MySqlGraphNativeParameter.CaptureNative(native);
            }
            else
            {
                native.Value = MySqlGraphNativeParameter.Snapshot(
                    parameter.Mapping,
                    native.Value);

                sealedParameters[index] = new MySqlGraphNativeParameter(
                    native,
                    parameter.Mapping);
            }

            // WHY: Bind through the actual mapping once. EF clones these input parameters;
            // its normal typed placeholder would evaluate a Host converter a second time.
            builder.AddRawParameter(parameter.Name, native);
        }

        return sealedParameters;
    }
}
