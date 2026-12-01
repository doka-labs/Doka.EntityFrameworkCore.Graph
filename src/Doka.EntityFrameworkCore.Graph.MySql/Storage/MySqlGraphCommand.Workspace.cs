namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal static partial class MySqlGraphCommand
{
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
}
