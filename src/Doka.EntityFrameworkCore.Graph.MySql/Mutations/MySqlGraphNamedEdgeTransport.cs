namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Uses the inspection's current locked population for both classification and readback.</summary>
internal sealed class MySqlGraphNamedEdgeTransport : IGraphNamedEdgeTransport
{
    private readonly MySqlGraphWriteProtection _protection;

    internal MySqlGraphNamedEdgeTransport(
        MySqlGraphWriteProtection protection
    )
    {
        _protection = protection;
    }

    /// <inheritdoc />
    public bool ResolveStoredEndpoints => true;

    /// <inheritdoc />
    public async Task ReadNamedAsync(
        GraphNamedEdgeCommand statement,
        Action<DbDataReader> capture,
        CancellationToken cancellationToken
    )
    {
        _protection.Validate();
        var frame = _protection.Frame;
        RelationalDataReader? reader = null;
        Exception? failure = null;

        try
        {
            // WHY: Under RepeatableRead, a plain SELECT can observe an earlier transaction snapshot.
            var result = await MySqlGraphCommand
                .ReadMappedNativeAsync(
                    frame,
                    $$"""{{statement.Text}} LOCK IN SHARE MODE""",
                    Bind(statement),
                    cancellationToken)
                .ConfigureAwait(false);

            reader = result.Reader;
            var native = result.NativeReader
                ?? throw GraphRelationalMutationRows.Invariant("A named mutation requires a genuine native reader.");

            while (await native
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                frame.Validate(cancellationToken);
                frame.Execution.AcquireTransition();
                capture(native);
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await MySqlGraphMutationCleanup
            .DisposeAsync(frame.Boundary, reader, failure)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(failure);
        _protection.Validate();
    }

    /// <inheritdoc />
    public async Task<int> InsertNamedAsync(
        GraphNamedEdgeCommand statement,
        CancellationToken cancellationToken
    )
    {
        var scope = _protection.Frame;

        if (!scope.Boundary.HasQualifiedRollbackMarker)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.IncompatibleReadView,
                "A named mutation requires its qualified local rollback marker.");
        }

        var parameters = Bind(statement);
        _protection.BeforeEffect();
        var count = await MySqlGraphCommand
            .ExecuteAsync(scope.Lease, scope.Execution, statement.Text, parameters, cancellationToken)
            .ConfigureAwait(false);

        MySqlGraphMutationGroup.MarkChanged(scope);

        return count;
    }

    private static MySqlGraphParameter[] Bind(
        GraphNamedEdgeCommand statement
    )
    {
        var parameters = new MySqlGraphParameter[statement.Parameters.Count];

        for (var index = 0; index < parameters.Length; index++)
        {
            var (name, property, value) = statement.Parameters[index];
            parameters[index] = new MySqlGraphParameter(name, property.GetRelationalTypeMapping(), value, false);
        }

        return parameters;
    }
}
