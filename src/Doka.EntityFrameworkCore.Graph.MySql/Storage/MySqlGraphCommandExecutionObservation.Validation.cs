namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphCommandExecutionObservation
{
    private bool MatchesNative(
        DbCommand command
    ) => command is MySqlCommand native
        && _lease.NativeConnection.State is ConnectionState.Open
        && ReferenceEquals(native.Connection, _lease.NativeConnection)
        && ReferenceEquals(native.Transaction, _lease.NativeTransaction);

    /// <summary>Rechecks borrowed workspace inputs after final Host callbacks and before actual effects.</summary>
    internal void ValidateWorkspaceInputs()
    {
        lock (_gate)
        {
            if (_active && _envelope.Purpose is Purpose.Workspace)
            {
                _envelope
                    .Dependency
                    .GetValueOrDefault()
                    .RequireCurrent();
            }
        }
    }

    /// <summary>Requires the selected purpose's exact sealed command after final Host callbacks.</summary>
    internal void ValidateProtectionCommand(
        DbCommand command
    )
    {
        lock (_gate)
        {
            if (_active && !_ambiguous)
            {
                _envelope.SourceOwner?.RequireDependency();
                _envelope.SourceOwner?.RequireSourceColumns();
                _envelope.PointOwner?.RequireCurrent();

                if (_envelope.Purpose is Purpose.TypedRead)
                {
                    _envelope.Dependency!.Value.RequireCurrent();
                }
            }

            if (_active
                && _envelope.ExpectedSql is { } expected
                && (!MatchesNative(command)
                    || !StringComparer.Ordinal.Equals(expected, command.CommandText)
                    || !MatchesOrdinaryEnvelope(command)))
            {
                throw EnvelopeFailure(parameters: false);
            }

            if (_active && !MatchesReadParameters(command))
            {
                throw EnvelopeFailure(parameters: true);
            }
        }
    }

    private bool MatchesReadParameters(
        DbCommand command
    )
    {
        if (_envelope.Parameters is not { } parameters)
        {
            return true;
        }

        if (command.Parameters.Count != parameters.Length)
        {
            return false;
        }

        for (var index = 0; index < parameters.Length; index++)
        {
            if (!parameters[index]
                .Matches(command.Parameters[index]))
            {
                return false;
            }
        }

        return true;
    }

    private bool MatchesOrdinaryEnvelope(
        DbCommand command
    ) => !HasOrdinaryEnvelope
        || (command.CommandType is CommandType.Text && command.CommandTimeout == _envelope.Timeout);

    // WHY: A mapped column value carries the CLR type of its EF Core property; EF Core and ADO.NET exchange it as
    // object.
    private object CaptureProtectionInput(
        long version,
        DbCommand command,
        DbDataReader reader,
        string name,
        RelationalTypeMapping mapping
    )
    {
        lock (_gate)
        {
            if (_envelope.Purpose is Purpose.ProtectionRead
                && SuccessfulNativeReader(version, command, reader) is not null
                && _envelope.Parameters is { } parameters)
            {
                for (var index = 0; index < parameters.Length; index++)
                {
                    if (parameters[index]
                        .HasName(name))
                    {
                        var retained = parameters[index]
                            .RetainValue(mapping);

                        if (SuccessfulNativeReader(version, command, reader) is not null)
                        {
                            return retained;
                        }

                        break;
                    }
                }
            }

            throw new GraphMutationRejectedException(
                GraphMutationRejectionReason.StateInvariantViolation,
                "The native prefix requires its exact successful sealed input.");
        }
    }
}
