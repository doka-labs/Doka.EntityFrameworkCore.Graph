namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphHostProofAuthority
{
    // WHY: This is an identity token whose owner type differs per caller; it is only compared by reference.
    /// <summary>Joins one actual live rental; the returned handle owns only its own opaque membership.</summary>
    internal Participation Join(
        MySqlGraphSessionLease lease,
        GraphContextRental rental
    )
    {
        lease.ValidateChildRental(rental);
        RequireNative(lease.NativeConnection, lease.NativeTransaction);
        var key = new object();

        lock (_gate)
        {
            RequireCurrent();

            // WHY: An observed begin need not ever join a rental. Allocate membership storage
            // only for an actual participant and release its peak capacity when the epoch retires.
            (_participants ??= new HashSet<object>(ReferenceEqualityComparer.Instance)).Add(key);
        }

        return new Participation(this, key, rental);
    }

    /// <summary>Observes one existing logical frame; this is lifecycle protection, not B/P evidence.</summary>
    internal FrameRegistration EnterFrame(
        MySqlGraphMutationScope scope
    )
    {
        scope.Lease.ValidateNativeTransaction();
        RequireNative(scope.Lease.NativeConnection, scope.Lease.NativeTransaction);
        var registration = new FrameRegistration(this, scope);

        lock (_gate)
        {
            RequireCurrent();

            if (_frame is not null)
            {
                throw Invalid("A different live graph frame already owns this native epoch.");
            }

            _frame = registration;
        }

        return registration;
    }

    /// <summary>Rejects native completion before IO when an existing frame still owns its boundary.</summary>
    internal void BeforeCompletion(
        DbTransaction transaction
    )
    {
        Exception? rejection = null;
        EfLoan? loan;

        lock (_gate)
        {
            if (!ReferenceEquals(transaction, Transaction))
            {
                return;
            }

            if (_frame is { } frame)
            {
                rejection = frame.Rejection ??= Invalid(
                    "The Host cannot commit or roll back while a graph frame still owns its native boundary.");
            }
            else
            {
                _retired = true;
                _participants = null;
                _proofs = null;
            }

            loan = _loan;
        }

        // WHY: Releasing a child rental gate may invoke another owner. Metadata locks never
        // enclose rental validation, external callbacks, EF calls or disposal.
        loan?.Dispose();
        GraphReadCleanup.Throw(rejection);
    }

    /// <summary>Retires this epoch permanently without claiming whether the native transaction completed.</summary>
    internal void Retire()
    {
        EfLoan? loan;

        lock (_gate)
        {
            _retired = true;
            _participants = null;
            _proofs = null;

            if (_frame is { } frame)
            {
                frame.Rejection ??= Invalid("The observed native epoch ended or changed during this graph frame.");
            }

            loan = _loan;
        }

        loan?.Dispose();
    }

    private EfLoan BeginEfChild(
        FrameRegistration registration,
        Participation participant
    )
    {
        participant.Validate();
        Validate(registration);
        var contextGate = registration.Scope.Lease.AcquireChildContext(participant.Rental);
        var loan = new EfLoan(this, participant.Key, contextGate);

        try
        {
            lock (_gate)
            {
                RequireCurrent();

                // WHY: A compatible completing wrapper can publish a sticky rejection while
                // the child rental is being validated outside this metadata lock. Publication
                // must recheck that exact fact before the loan becomes observable.
                GraphReadCleanup.Throw(registration.Rejection);

                if (!ReferenceEquals(_frame, registration)
                    || _loan is not null
                    || _participants?.Contains(participant.Key) is not true)
                {
                    throw Invalid("The admitted child cannot borrow this actual frame and rental.");
                }

                // WHY: The actual child producer can invoke Host code before successful command
                // logging runs. Record conservative effects before lending, independent of logging;
                // this is neither command admission nor proof that a write occurred.
                registration.Scope.Boundary.RecordPossibleEffect();
                _loan = loan;
            }

            return loan;
        }
        catch
        {
            contextGate?.Dispose();

            throw;
        }
    }

    private void EndEfChild(
        EfLoan loan
    )
    {
        lock (_gate)
        {
            if (ReferenceEquals(_loan, loan))
            {
                _loan = null;
            }
        }
    }

    // WHY: This is an identity token whose owner type differs per caller; it is only compared by reference.
    private void Leave(
        object key
    )
    {
        EfLoan? loan = null;

        lock (_gate)
        {
            _participants?.Remove(key);

            if (_loan is { } current
                && ReferenceEquals(current.ParticipantKey, key))
            {
                loan = current;

                if (_frame is { } frame)
                {
                    frame.Rejection ??= Invalid("The admitted Host rental ended during its graph child.");
                }
            }
        }

        loan?.Dispose();
    }

    private void LeaveFrame(
        FrameRegistration registration
    )
    {
        EfLoan? loan = null;

        lock (_gate)
        {
            if (ReferenceEquals(_frame, registration))
            {
                _frame = null;
                loan = _loan;
            }
        }

        loan?.Dispose();
    }
}
