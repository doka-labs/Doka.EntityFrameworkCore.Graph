namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class MySqlGraphMutationScope
{
    /// <summary>Records an actual withdrawn instance only after its real retained before owners are verified.</summary>
    internal async Task RecordEndedInstanceAsync(
        MySqlGraphWriteProtection protection,
        IReadOnlyList<MySqlGraphWriteProtection.ProtectedRow> owners,
        CancellationToken cancellationToken
    )
    {
        Validate(cancellationToken);
        protection.Validate();

        if (!ReferenceEquals(protection.Frame, this)
            || owners.Count == 0
            || Ended is not null)
        {
            throw new InvalidOperationException("An ended instance requires its actual retained before owners.");
        }

        // WHY: Validate instance-owner addresses before recording native absence evidence for the ended instance.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var ownerIndex = 0; ownerIndex < owners.Count; ownerIndex++)
        {
            var owner = owners[ownerIndex];

            if (owner.Source.Kind is not GraphSourceKind.Instance)
            {
                throw new InvalidOperationException("An ended instance cannot be proved by another source role.");
            }

            _ = protection.LifecycleAddress(owner);
        }

        await protection
            .RequireLifecycleInstanceAbsentAsync(cancellationToken)
            .ConfigureAwait(false);

        Ended = new EndedInstance(this, protection);
    }

    /// <summary>Lends exact before-protected lifecycle owners to the explicitly nested Host save.</summary>
    internal IDisposable AdmitLifecycleRetirements(
        MySqlGraphWriteProtection protection,
        IReadOnlyList<MySqlGraphWriteProtection.ProtectedRow> rows
    )
    {
        Validate(CancellationToken.None);
        protection.Validate();

        if (!ReferenceEquals(protection.Frame, this)
            || _lifecycleRetirements is not null)
        {
            throw new InvalidOperationException("Lifecycle retirement requires its unique actual frame owner.");
        }

        // WHY: Validate each retained lifecycle address before storing the nested Host save admission.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var rowIndex = 0; rowIndex < rows.Count; rowIndex++)
        {
            var row = rows[rowIndex];

            _ = protection.LifecycleAddress(row);
        }

        Execution.Retain(rows.Count);

        try
        {
            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            var admission = new LifecycleRetirementIntent(this, rows.ToArray());
            _lifecycleRetirements = admission;

            return admission;
        }
        catch
        {
            Execution.Release(rows.Count);

            throw;
        }
    }

    /// <summary>Admits ending only for actual retained instance-owner rows in this same native frame.</summary>
    internal IDisposable BeginInstanceEnd(
        MySqlGraphWriteProtection protection,
        IReadOnlyList<MySqlGraphWriteProtection.ProtectedRow> owners
    )
    {
        Validate(CancellationToken.None);
        protection.Validate();

        if (!ReferenceEquals(protection.Frame, this)
            || _endingInstance is not null
            || owners.Count == 0)
        {
            throw new InvalidOperationException("Instance ending requires its unique actual protected owner set.");
        }

        // WHY: Require actual instance-source owner addresses before creating the instance-end intent.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var ownerIndex = 0; ownerIndex < owners.Count; ownerIndex++)
        {
            var owner = owners[ownerIndex];

            if (owner.Source.Kind is not GraphSourceKind.Instance)
            {
                throw new InvalidOperationException("Instance ending cannot be admitted by another source role.");
            }

            _ = protection.LifecycleAddress(owner);
        }

        var intent = new InstanceEndIntent(this, protection);
        _endingInstance = intent;

        return intent;
    }

    /// <summary>Verifies actual authoritative absence for this exact admitted ending instance.</summary>
    internal async ValueTask<bool> TryVerifyEndingInstanceAsync(
        MySqlGraphWriteProtection protection,
        CancellationToken cancellationToken
    )
    {
        Validate(cancellationToken);

        if (_endingInstance is not { } ending
            || !ReferenceEquals(protection.Frame, this)
            || !ReferenceEquals(protection.Descriptor, ending.Protection.Descriptor))
        {
            return false;
        }

        ending.Protection.Validate();
        var key = protection
                .Descriptor
                .Sources
                .Select(source => source.GraphKey)
                .FirstOrDefault(candidate => candidate is not null)
            ?? throw new InvalidOperationException("An admitted instance has no complete native graph coordinates.");

        var comparison = await MySqlGraphNativeLiteralEquality
            .CompareKeysAsync(
                this,
                key,
                protection.GraphKey.Split(key),
                ending.Protection.GraphKey.Split(key),
                cancellationToken)
            .ConfigureAwait(false);

        if (comparison != 0)
        {
            return false;
        }

        await protection
            .RequireLifecycleInstanceAbsentAsync(cancellationToken)
            .ConfigureAwait(false);

        return true;
    }

    /// <summary>Retains real current absence on the same still-owned native mutation frame.</summary>
    internal sealed class EndedInstance
    {
        private readonly MySqlGraphWriteProtection _protection;
        private readonly MySqlGraphMutationScope _scope;

        internal EndedInstance(
            MySqlGraphMutationScope scope,
            MySqlGraphWriteProtection protection
        )
        {
            _scope = scope;
            _protection = protection;
        }

        internal async Task RequireCurrentAsync(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            GraphInstanceKey graphKey,
            CancellationToken cancellationToken
        )
        {
            if (!ReferenceEquals(frame, _scope)
                || !ReferenceEquals(frame.Ended, this)
                || !ReferenceEquals(binding.Context, frame.Lease.Context)
                || !ReferenceEquals(binding.Descriptor, _protection.Descriptor))
            {
                throw new InvalidOperationException("The ended-instance evidence belongs to another native owner.");
            }

            frame.Lease.ValidateChildRental(binding.Rental);
            frame.Validate(cancellationToken);
            var key = binding
                .Descriptor
                .Sources
                .Select(source => source.GraphKey)
                .First(candidate => candidate is not null)!;

            var compared = await MySqlGraphNativeLiteralEquality
                .CompareKeysAsync(
                    frame,
                    key,
                    _protection.GraphKey.Split(key),
                    graphKey.Split(key),
                    cancellationToken)
                .ConfigureAwait(false);

            if (compared != 0)
            {
                throw new InvalidOperationException("The ended-instance evidence addresses another graph instance.");
            }

            await _protection
                .RequireLifecycleInstanceAbsentAsync(cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private sealed class LifecycleRetirementIntent : IDisposable
    {
        private readonly MySqlGraphWriteProtection.ProtectedRow[] _rows;
        private readonly MySqlGraphMutationScope _scope;

        private bool _disposed;

        public LifecycleRetirementIntent(
            MySqlGraphMutationScope scope,
            MySqlGraphWriteProtection.ProtectedRow[] rows
        )
        {
            _scope = scope;
            _rows = rows;
            Rows = Array.AsReadOnly(rows);
        }

        internal IReadOnlyList<MySqlGraphWriteProtection.ProtectedRow> Rows { get; }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;

            if (ReferenceEquals(_scope._lifecycleRetirements, this))
            {
                _scope._lifecycleRetirements = null;
            }

            _scope.Execution.Release(_rows.Length);
            Array.Clear(_rows);
        }
    }

    private sealed class InstanceEndIntent
        : IDisposable
    {
        private readonly MySqlGraphMutationScope _scope;

        public InstanceEndIntent(
            MySqlGraphMutationScope scope,
            MySqlGraphWriteProtection protection
        )
        {
            _scope = scope;
            Protection = protection;
        }

        internal MySqlGraphWriteProtection Protection { get; }

        public void Dispose()
        {
            if (ReferenceEquals(_scope._endingInstance, this))
            {
                _scope._endingInstance = null;
            }
        }
    }
}
