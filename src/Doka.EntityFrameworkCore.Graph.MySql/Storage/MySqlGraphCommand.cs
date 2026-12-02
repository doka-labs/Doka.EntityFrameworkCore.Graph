namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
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
