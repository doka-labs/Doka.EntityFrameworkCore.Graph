namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
// exchange them as object.
/// <summary>Preserves a parameter's actual native mapping and its unconverted model value.</summary>
internal sealed record MySqlGraphParameter(
    string Name,
    RelationalTypeMapping Mapping,
    object? Value,
    bool? IsNullable = null
);

/// <summary>Executes graph-owned SQL through EF's current connection, mapping and command diagnostics.</summary>
internal static partial class MySqlGraphCommand
{
    /// <summary>Binds mapped inputs once and preserves observed native operands without Host conversion.</summary>
    internal static DbParameter BindNativeParameter(
        DbCommand binding,
        MySqlGraphParameter parameter
    )
    {
        var name = $$"""@{{parameter.Name}}""";

        if (parameter.Value is NativeValue observed)
        {
            var value = MySqlGraphNativeParameter.SnapshotNative(observed.Value);
            var actual = parameter.Mapping.CreateParameter(binding, name, value, parameter.IsNullable);

            var matches = observed.Value is null
                ? actual.Value is null or DBNull
                : MySqlGraphNativeParameter.SameNativeValue(observed.Value, actual.Value);

            if (actual is not MySqlParameter
                || !matches)
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.QualificationUndetermined,
                    "The native scalar transport changed its genuine observed value.");
            }

            return actual;
        }

        return MySqlGraphNativeParameter.ReplayParameter(parameter.Value, name)
            ?? parameter.Mapping.CreateParameter(binding, name, parameter.Value, parameter.IsNullable);
    }

    // WHY: A mapped column value carries the CLR type of its EF Core property; EF Core and ADO.NET exchange it as
    // object.
    /// <summary>Copies a genuine owner's native scalar for subsequent raw parameter binding.</summary>
    internal static MySqlGraphParameter NativeParameter(
        string name,
        RelationalTypeMapping mapping,
        object? value,
        bool nullable
    ) => new(
        name,
        mapping,
        new NativeValue(MySqlGraphNativeParameter.SnapshotNative(value)),
        nullable);

    /// <summary>Creates a native command without exporting or rewriting any EF source-query SQL.</summary>
    internal static (IRelationalCommand Command, RelationalCommandParameterObject Parameters) Create(
        MySqlGraphSession session,
        string sql,
        IReadOnlyList<MySqlGraphParameter>? parameters = null
    )
    {
        session.ReadScope.Validate();

        return CreateCore(session.Context, session.Connection, sql, parameters);
    }

    /// <summary>Creates a command on the same native lease without requiring a read adapter.</summary>
    internal static (IRelationalCommand Command, RelationalCommandParameterObject Parameters) Create(
        MySqlGraphSessionLease lease,
        string sql,
        IReadOnlyList<MySqlGraphParameter>? parameters = null
    )
    {
        lease.ValidateNativeTransaction();

        return CreateCore(lease.Context, lease.Connection, sql, parameters, lease.CommandDiagnostics);
    }

    // WHY: EF Core supports only Dictionary<string, object> as a property-bag entity type, so these rows keep
    // that type.
    // https://learn.microsoft.com/ef/core/modeling/shadow-properties#property-bag-entity-types
    private static (IRelationalCommand Command, RelationalCommandParameterObject Parameters) CreateCore(
        DbContext context,
        IRelationalConnection connection,
        string sql,
        IReadOnlyList<MySqlGraphParameter>? parameters,
        IRelationalCommandDiagnosticsLogger? logger = null
    )
    {
        var builder = context
            .GetService<IRelationalCommandBuilderFactory>()
            .Create();

        var values = new Dictionary<string, object?>(parameters?.Count ?? 0, StringComparer.Ordinal);

        if (parameters is not null)
        {
            DbCommand? nativeBinding = null;

            try
            {
                // WHY: CreateCore appends parameters entries directly in their existing traversal order.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var index = 0; index < parameters.Count; index++)
                {
                    var parameter = parameters[index];

                    var replay = MySqlGraphNativeParameter.ReplayParameter(
                        parameter.Value,
                        $$"""@{{parameter.Name}}""");

                    if (replay is not null)
                    {
                        builder.AddRawParameter(parameter.Name, replay);
                    }
                    else if (parameter.Value is NativeValue)
                    {
                        // WHY: The capsule carries provider values. EF's mapped parameter would send
                        // the wrapper through the model converter instead of its native transport.
                        nativeBinding ??= connection.DbConnection.CreateCommand();
                        builder.AddRawParameter(parameter.Name, BindNativeParameter(nativeBinding, parameter));
                    }
                    else
                    {
                        builder.AddParameter(
                            parameter.Name,
                            $$"""@{{parameter.Name}}""",
                            parameter.Mapping,
                            parameter.IsNullable);

                        values.Add(parameter.Name, parameter.Value);
                    }
                }
            }
            finally
            {
                nativeBinding?.Dispose();
            }
        }

        builder.Append(sql);
        var command = builder.Build();
        var commandParameters = new RelationalCommandParameterObject(
            connection,
            values,
            null,
            context,
            logger ?? context.GetService<IRelationalCommandDiagnosticsLogger>(),
            CommandSource.Unknown);

        return (command, commandParameters);
    }

    /// <summary>Executes workspace DML/DDL without an independent retry, transaction or commit.</summary>
    internal static async ValueTask<int> ExecuteAsync(
        MySqlGraphSession session,
        string sql,
        IReadOnlyList<MySqlGraphParameter>? parameters,
        CancellationToken cancellationToken
    )
    {
        session.Validate(cancellationToken);
        var (command, values) = Create(session, sql, parameters);
        var result = await command
            .ExecuteNonQueryAsync(values, cancellationToken)
            .ConfigureAwait(false);

        session.Validate(cancellationToken);

        return result;
    }

    /// <summary>Opens an owned native reader; its caller must dispose it before any dependent command.</summary>
    internal static async ValueTask<RelationalDataReader> ReadAsync(
        MySqlGraphSession session,
        string sql,
        IReadOnlyList<MySqlGraphParameter>? parameters,
        CancellationToken cancellationToken
    )
    {
        session.Validate(cancellationToken);
        var (command, values) = Create(session, sql, parameters);

        return await command
            .ExecuteReaderAsync(values, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Executes native mutation SQL through the existing builder and execution clock.</summary>
    internal static async ValueTask<int> ExecuteAsync(
        MySqlGraphSessionLease lease,
        GraphExecutionScope execution,
        string sql,
        IReadOnlyList<MySqlGraphParameter>? parameters,
        CancellationToken cancellationToken
    )
    {
        execution.Checkpoint(cancellationToken);
        lease.MutationBoundary?.RecordPossibleEffect();
        var (command, values) = Create(lease, sql, parameters);
        using var executionOrigin = lease.BeginCommandExecution();
        using var observation = ObserveDispatch(lease, false);
        var affected = await command
            .ExecuteNonQueryAsync(values, cancellationToken)
            .ConfigureAwait(false);

        lease.ValidateNativeTransaction();
        execution.Checkpoint(cancellationToken);

        return affected;
    }

    /// <summary>Executes scratch effects with once-bound native inputs under the actual marker boundary.</summary>
    internal static ValueTask<int> ExecuteWorkspaceAsync(
        MySqlGraphMutationScope frame,
        string sql,
        IReadOnlyList<MySqlGraphParameter>? inputs,
        Action<int>? completed,
        CancellationToken cancellationToken
    ) => ExecuteWorkspaceAsync(frame, sql, inputs, completed, null, cancellationToken);

    /// <summary>Borrows genuine native input lifetimes without lending read-only effect permission.</summary>
    internal static ValueTask<int> ExecuteWorkspaceAsync(
        MySqlGraphMutationScope frame,
        string sql,
        IReadOnlyList<MySqlGraphParameter>? inputs,
        MySqlGraphNativeReadDependency actualInputs,
        Action<int>? completed,
        CancellationToken cancellationToken
    )
    {
        frame.Validate(cancellationToken);

        if (!ReferenceEquals(actualInputs.Frame, frame))
        {
            throw new GraphMutationRejectedException(
                GraphMutationRejectionReason.StateInvariantViolation,
                "The scratch inputs belong to another actual mutation frame.");
        }

        actualInputs.RequireCurrent();
        frame.RequireEffectBoundary();

        return ExecuteWorkspaceAsync(
            frame.Lease,
            frame.Execution,
            sql,
            inputs,
            completed,
            null,
            actualInputs,
            cancellationToken);
    }

    /// <summary>Executes only the closed observed-page copy and records its original native completion.</summary>
    internal static ValueTask<int> CopyObservedPageAsync(
        MySqlGraphWriteProtection.ObservedCopy copy,
        CancellationToken cancellationToken
    )
    {
        copy.RequireCurrent();

        return ExecuteWorkspaceAsync(
            copy.Frame,
            copy.Sql,
            copy.Parameters,
            MySqlGraphNativeReadDependency.FromObservedCopy(copy),
            copy.CompleteNative,
            cancellationToken);
    }

    /// <summary>Preserves original ADO failure evidence independently of the Host's primary exception.</summary>
    private static ValueTask<int> ExecuteWorkspaceAsync(
        MySqlGraphMutationScope frame,
        string sql,
        IReadOnlyList<MySqlGraphParameter>? inputs,
        Action<int>? completed,
        Action<MySqlGraphNativeCommandFailure>? failed,
        CancellationToken cancellationToken
    )
    {
        frame.Validate(cancellationToken);
        frame.RequireEffectBoundary();

        return ExecuteWorkspaceAsync(
            frame.Lease,
            frame.Execution,
            sql,
            inputs,
            completed,
            failed,
            cancellationToken);
    }

    /// <summary>Shares genuine workspace execution with query leases without creating a mutation frame.</summary>
    internal static ValueTask<int> ExecuteWorkspaceAsync(
        MySqlGraphSessionLease lease,
        GraphExecutionScope execution,
        string sql,
        IReadOnlyList<MySqlGraphParameter>? inputs,
        Action<int>? completed,
        CancellationToken cancellationToken
    ) => ExecuteWorkspaceAsync(
        lease,
        execution,
        sql,
        inputs,
        completed,
        null,
        cancellationToken);

    /// <summary>Executes the TYPELIB observer's owned scratch commands without borrowing graph effect rights.</summary>
    internal static async ValueTask<int> ExecuteFiniteMetadataScratchAsync(
        MySqlGraphWorksetContext context,
        string sql,
        IReadOnlyList<MySqlGraphParameter>? inputs,
        Action<int>? completed,
        CancellationToken cancellationToken
    )
    {
        var owner = context.RequireFiniteScratch(sql, inputs, cancellationToken);
        var lease = owner.NativeLease;
        var (command, sealedInputs) = CreateWorkspaceCommand(lease, sql, inputs);

        // WHY: TYPELIB observation creates no original/private/adjacency effect. Its temporary
        // CREATE and DROP retain their actual ownership receipts even before graph protection or
        // during an outstanding metadata observation. General workspace effects keep their guard.
        var result = await ExecuteWorkspaceCoreAsync(
                lease,
                command,
                sql,
                sealedInputs,
                completed,
                null,
                default,
                false,
                cancellationToken)
            .ConfigureAwait(false);

        owner.Validate(cancellationToken);

        return result;
    }

    /// <summary>Lends original workspace failure evidence on a query lease without fabricating a frame.</summary>
    internal static ValueTask<int> ExecuteWorkspaceAsync(
        MySqlGraphSessionLease lease,
        GraphExecutionScope execution,
        string sql,
        IReadOnlyList<MySqlGraphParameter>? inputs,
        Action<int>? completed,
        Action<MySqlGraphNativeCommandFailure>? failed,
        CancellationToken cancellationToken
    ) => ExecuteWorkspaceAsync(
        lease,
        execution,
        sql,
        inputs,
        completed,
        failed,
        default,
        cancellationToken);

    private static async ValueTask<int> ExecuteWorkspaceAsync(
        MySqlGraphSessionLease lease,
        GraphExecutionScope execution,
        string sql,
        IReadOnlyList<MySqlGraphParameter>? inputs,
        Action<int>? completed,
        Action<MySqlGraphNativeCommandFailure>? failed,
        MySqlGraphNativeReadDependency actualInputs,
        CancellationToken cancellationToken
    )
    {
        execution.Checkpoint(cancellationToken);
        actualInputs.RequireCurrent();
        var (command, sealedInputs) = CreateWorkspaceCommand(lease, sql, inputs);
        actualInputs.RequireCurrent();
        execution.Checkpoint(cancellationToken);
        lease.MutationBoundary?.RecordPossibleEffect();
        var affected = await ExecuteWorkspaceCoreAsync(
                lease,
                command,
                sql,
                sealedInputs,
                completed,
                failed,
                actualInputs,
                false,
                cancellationToken)
            .ConfigureAwait(false);

        lease.ValidateNativeTransaction();
        execution.Checkpoint(cancellationToken);

        return affected;
    }

    /// <summary>Executes owned scratch cleanup independently of the expired forward clock and token.</summary>
    internal static ValueTask<int> ExecuteCleanupAsync(
        MySqlGraphSessionLease lease,
        string sql,
        IReadOnlyList<MySqlGraphParameter>? inputs,
        CancellationToken cleanupCancellationToken
    )
    {
        cleanupCancellationToken.ThrowIfCancellationRequested();
        var (command, sealedInputs) = CreateWorkspaceCommand(lease, sql, inputs);

        return ExecuteWorkspaceCoreAsync(
            lease,
            command,
            sql,
            sealedInputs,
            null,
            null,
            default,
            true,
            cleanupCancellationToken);
    }

    private static async ValueTask<int> ExecuteWorkspaceCoreAsync(
        MySqlGraphSessionLease lease,
        IRelationalCommand command,
        string sql,
        MySqlGraphNativeParameter[] sealedInputs,
        Action<int>? completed,
        Action<MySqlGraphNativeCommandFailure>? failed,
        MySqlGraphNativeReadDependency actualInputs,
        bool cleanup,
        CancellationToken cancellationToken
    )
    {
        using var executionOrigin = lease.BeginNativeWorkspaceExecution(cleanup, sql, sealedInputs, actualInputs);
        var values = new RelationalCommandParameterObject(
            lease.Connection,
            null,
            null,
            lease.Context,
            lease.CommandDiagnostics,
            CommandSource.Unknown);

        using var observation = ObserveDispatch(lease, cleanup);
        Exception? failure = null;
        int? affected = null;

        try
        {
            await command
                .ExecuteNonQueryAsync(values, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        try
        {
            if (executionOrigin.OriginalWorkspaceFailure() is { } original)
            {
                failed?.Invoke(original);
            }

            affected = executionOrigin.SuccessfulNativeNonQueryCount();

            if (affected is { } actual)
            {
                completed?.Invoke(actual);
            }
            else if (failure is null)
            {
                failure = new GraphMutationRejectedException(
                    GraphMutationRejectionReason.StateInvariantViolation,
                    "The scratch command has no genuine nonsuppressed native completion.");
            }
        }
        catch (Exception completionFailure)
        {
            failure = true switch
            {
                _ when failure is null => completionFailure,
                _ when lease.MutationBoundary is { } boundary => MySqlGraphMutationCleanup.Append(
                    boundary,
                    failure,
                    completionFailure),
                _ => GraphReadCleanup.Combine(failure, completionFailure),
            };
        }

        try
        {
            // WHY: A revoked input cannot erase ownership of an effect already completed by the driver.
            actualInputs.RequireCurrent();
        }
        catch (Exception inputFailure)
        {
            failure = true switch
            {
                _ when failure is null => inputFailure,
                _ when lease.MutationBoundary is { } boundary => MySqlGraphMutationCleanup.Append(
                    boundary,
                    failure,
                    inputFailure),
                _ => GraphReadCleanup.Combine(failure, inputFailure),
            };
        }

        GraphReadCleanup.Throw(failure);

        return affected
            ?? throw new GraphMutationRejectedException(
                GraphMutationRejectionReason.StateInvariantViolation,
                "The scratch command lost its actual native completion.");
    }

    private static (IRelationalCommand Command, MySqlGraphNativeParameter[] Inputs)
        CreateWorkspaceCommand(
            MySqlGraphSessionLease lease,
            string sql,
            IReadOnlyList<MySqlGraphParameter>? inputs
        )
    {
        lease.ValidateNativeTransaction();
        var builder = lease
            .Context
            .GetService<IRelationalCommandBuilderFactory>()
            .Create();

        var sealedInputs = inputs is null or { Count: 0 }
            ? Array.Empty<MySqlGraphNativeParameter>()
            : new MySqlGraphNativeParameter[inputs.Count];

        if (inputs is not null)
        {
            using var binding = lease.NativeConnection.CreateCommand();

            for (var index = 0; index < inputs.Count; index++)
            {
                var input = inputs[index];

                if (BindNativeParameter(binding, input) is not MySqlParameter
                    {
                        Direction: ParameterDirection.Input,
                    } native
                    || !MySqlGraphNativeParameter.Supports(native.Value))
                {
                    throw new GraphMutationRejectedException(
                        GraphMutationRejectionReason.StateInvariantViolation,
                        "The scratch command requires its actual bound native scalar inputs.");
                }

                sealedInputs[index] = MySqlGraphNativeParameter.CaptureNative(native);
                builder.AddRawParameter(
                    input.Name,
                    sealedInputs[index]
                        .CreateNativeParameter());
            }
        }

        return (builder
            .Append(sql)
            .Build(), sealedInputs);
    }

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
            query.Frame.Validate(cancellationToken);
            query.RequireDependency();
            query.RequireSourceColumns();
            prepared = query.CreateDbCommand();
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

                if (prepared is not MySqlCommand { CommandType: CommandType.Text } native
                    || !ReferenceEquals(native.Connection, frame.Lease.NativeConnection)
                    || !ReferenceEquals(native.Transaction, frame.Lease.NativeTransaction))
                {
                    throw new GraphQueryException(
                        GraphQueryFailureReason.QualificationUndetermined,
                        "The ordinary query did not prepare its exact current native command.");
                }

                sql = native.CommandText;
                timeout = native.CommandTimeout;
                inputs = native.Parameters.Count == 0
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

                command = builder
                    .Append(sql)
                    .Build();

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

        var sealedParameters = parameters.Count == 0
            ? Array.Empty<MySqlGraphNativeParameter>()
            : new MySqlGraphNativeParameter[parameters.Count];

        // WHY: MySqlCommand.DisposeAsync calls synchronous Dispose and returns a completed ValueTask.
        // Synchronous disposal performs the same cleanup without an asynchronous state transition.
        // ReSharper disable once UseAwaitUsing
        using (var binding = lease.NativeConnection.CreateCommand())
        {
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
        }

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

    /// <summary>Opens a native forward reader under the same execution and lease guards.</summary>
    internal static ValueTask<RelationalDataReader> ReadAsync(
        MySqlGraphSessionLease lease,
        GraphExecutionScope execution,
        string sql,
        IReadOnlyList<MySqlGraphParameter>? parameters,
        CancellationToken cancellationToken
    )
    {
        execution.Checkpoint(cancellationToken);

        return ReadCoreAsync(lease, sql, parameters, false, cancellationToken);
    }

    /// <summary>Opens cleanup evidence without reusing an expired forward clock or operation token.</summary>
    /// <remarks>The original rental, native session, database and transaction guards remain mandatory.</remarks>
    internal static ValueTask<RelationalDataReader> ReadCleanupAsync(
        MySqlGraphSessionLease lease,
        string sql,
        IReadOnlyList<MySqlGraphParameter>? parameters,
        CancellationToken cleanupCancellationToken
    ) => ReadCoreAsync(lease, sql, parameters, true, cleanupCancellationToken);

    /// <summary>Shares actual reader dispatch while preserving the caller's explicit forward/cleanup purpose.</summary>
    private static async ValueTask<RelationalDataReader> ReadCoreAsync(
        MySqlGraphSessionLease lease,
        string sql,
        IReadOnlyList<MySqlGraphParameter>? parameters,
        bool cleanup,
        CancellationToken cleanupCancellationToken
    )
    {
        cleanupCancellationToken.ThrowIfCancellationRequested();
        var (command, values) = Create(lease, sql, parameters);
        using var executionOrigin = lease.BeginCommandExecution(cleanup);
        using var observation = ObserveDispatch(lease, cleanup);

        return await ExecuteReaderAsync(lease, command, values, cleanupCancellationToken)
            .ConfigureAwait(false);
    }

    private static async ValueTask<RelationalDataReader> ExecuteReaderAsync(
        MySqlGraphSessionLease lease,
        IRelationalCommand command,
        RelationalCommandParameterObject values,
        CancellationToken cleanupCancellationToken
    )
    {
        try
        {
            return await command
                .ExecuteReaderAsync(values, cleanupCancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception primary) when (values.Logger is MySqlGraphCommandDiagnostics diagnostics
            && diagnostics.TakeRejectedReaderCreation(primary))
        {
            // WHY: EF's reader creation occurs after its own OpenAsync and before its execution
            // finally. Only this adapter's proved rejected creation leaves that extra reference
            // for this actual producer to close; the Graph lease/base Host references remain owned.
            try
            {
                lease.ValidateOwnership();
                await lease
                    .Connection
                    .CloseAsync()
                    .ConfigureAwait(false);
            }
            catch (Exception closeFailure)
            {
                diagnostics.RecordReaderCreationCleanup(primary, closeFailure);
            }

            throw;
        }
    }

    /// <summary>Marks actual producer dispatch; command text and result counts confer no authority.</summary>
    private static MySqlGraphHostProofAuthority.DispatchObservation ObserveDispatch(
        MySqlGraphSessionLease lease,
        bool cleanup
    ) => lease.HostProofAuthority?.ObserveGraphDispatch(lease, cleanup) ?? default;

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private sealed record NativeValue(object? Value);
}
