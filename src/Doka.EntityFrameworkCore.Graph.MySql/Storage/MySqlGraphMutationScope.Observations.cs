namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphMutationScope
{
    /// <summary>Reserves this frame before its actual native table producer awaits preparation or dispatch.</summary>
    internal void BeginProtectionRead(
        MySqlGraphNativeProtectionRead read,
        CancellationToken cancellationToken
    )
    {
        Validate(cancellationToken);

        if (_pendingNativeObservation is not null)
        {
            throw new GraphMutationRejectedException(
                GraphMutationRejectionReason.StateInvariantViolation,
                "Another actual native observation is still pending.");
        }

        read.RequireOpeningOwner(this);
        _pendingNativeObservation = read;
    }

    /// <summary>Requires the unchanged actual producer without conferring a closed-reader receipt.</summary>
    internal void RequirePendingProtectionRead(
        MySqlGraphNativeProtectionRead read
    )
    {
        Validate(CancellationToken.None);

        if (!ReferenceEquals(_pendingNativeObservation, read))
        {
            throw new GraphMutationRejectedException(
                GraphMutationRejectionReason.StateInvariantViolation,
                "The actual native table producer no longer owns this frame's pending observation.");
        }
    }

    /// <summary>Adopts the same pending producer after cleanup without releasing its preparation lifetime.</summary>
    internal ProtectionCompletion BeginProtectionCompletion(
        MySqlGraphNativeProtectionRead read,
        CancellationToken cancellationToken
    )
    {
        Validate(cancellationToken);
        RequirePendingProtectionRead(read);
        read.RequireCompletionOwner(this);

        return new ProtectionCompletion(this, read);
    }

    /// <summary>Retains a real held range while its exact mapped table is observed through native catalogs.</summary>
    internal NativeObservation BeginNativeMetadataObservation(
        MySqlGraphPhysicalSource.Range heldRange,
        IEntityType metadata,
        CancellationToken cancellationToken
    )
    {
        heldRange.RequireCurrent(this);

        if (!ReferenceEquals(heldRange.Table.Metadata, metadata)
            || !ReferenceEquals(metadata.Model, Lease.Context.Model))
        {
            throw new GraphMutationRejectedException(
                GraphMutationRejectionReason.StateInvariantViolation,
                "The native metadata observation requires its held range's exact mapped table.");
        }

        return BeginNativeObservation(heldRange, cancellationToken);
    }

    /// <summary>Retains this actual frame through a read-only scalar observation and its reader cleanup.</summary>
    /// <remarks>This loan supplies neither native participation nor permission to establish a marker.</remarks>
    internal NativeObservation BeginNativeScalarObservation(
        CancellationToken cancellationToken
    ) => BeginNativeObservation(this, cancellationToken);

    // WHY: This is an identity token of an owner whose type differs per caller; it is only compared by reference.
    private NativeObservation BeginNativeObservation(
        object owner,
        CancellationToken cancellationToken
    )
    {
        Validate(cancellationToken);

        if (_pendingNativeObservation is not null)
        {
            throw new GraphMutationRejectedException(
                GraphMutationRejectionReason.StateInvariantViolation,
                "Another actual native observation is still pending.");
        }

        var version = checked(_nativeObservationVersion + 1);
        _pendingNativeObservation = owner;
        _nativeObservationVersion = version;

        return new NativeObservation(this, owner, version);
    }

    /// <summary>Returns only this exact producer after successful completion or finished failure cleanup.</summary>
    internal void EndProtectionRead(
        MySqlGraphNativeProtectionRead read
    )
    {
        if (ReferenceEquals(_pendingNativeObservation, read))
        {
            _pendingNativeObservation = null;
        }
    }

    // WHY: This is an identity token of an owner whose type differs per caller; it is only compared by reference.
    private void EndNativeObservation(
        object owner,
        long version
    )
    {
        // WHY: A copied earlier loan can outlive its disposal. Its matching owner alone
        // must not release a newer observation on that same frame or retained range.
        if (_nativeObservationVersion == version
            && ReferenceEquals(_pendingNativeObservation, owner))
        {
            _pendingNativeObservation = null;
        }
    }

    /// <summary>Returns only this exact read-only observation; it grants no protection or marker receipt.</summary>
    internal readonly struct NativeObservation : IDisposable
    {
        private readonly MySqlGraphMutationScope _scope;

        // WHY: The owner is an identity token of the observing component, which differs per observer kind; the
        // scope compares it only by reference.
        private readonly object _owner;
        private readonly long _version;

        // WHY: This is an identity token of an owner whose type differs per caller; it is only compared by reference.
        public NativeObservation(
            MySqlGraphMutationScope scope,
            object owner,
            long version
        )
        {
            _scope = scope;
            _owner = owner;
            _version = version;
        }

        /// <summary>Requires this exact pending metadata loan and its held native table owner.</summary>
        internal void RequireMetadataCurrent(

            // WHY: The caller presents its owner; the check rejects one that is not this instance's own.
            // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Global
            MySqlGraphMutationScope expectedFrame,
            MySqlGraphPhysicalSource.Range heldRange,

            // WHY: The metadata is only checked against the held range's exact mapped table.
            // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Global
            IEntityType metadata,
            CancellationToken cancellationToken
        )
        {
            if (_scope is null
                || !ReferenceEquals(_scope, expectedFrame)
                || !ReferenceEquals(_owner, heldRange)
                || _scope._nativeObservationVersion != _version
                || !ReferenceEquals(_scope._pendingNativeObservation, _owner)
                || !ReferenceEquals(heldRange.Table.Metadata, metadata)
                || !ReferenceEquals(metadata.Model, _scope.Lease.Context.Model))
            {
                throw new GraphMutationRejectedException(
                    GraphMutationRejectionReason.StateInvariantViolation,
                    "The native metadata observation is not this frame and range's exact current pending loan.");
            }

            heldRange.RequireCurrent(_scope);
            _scope.Validate(cancellationToken);
        }

        /// <summary>Requires this exact pending scalar loan on its unchanged actual frame.</summary>
        internal void RequireScalarCurrent(

            // WHY: The caller presents its owner; the check rejects one that is not this instance's own.
            // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Global
            MySqlGraphMutationScope expectedFrame,
            CancellationToken cancellationToken
        )
        {
            if (_scope is null
                || !ReferenceEquals(_scope, expectedFrame)
                || !ReferenceEquals(_owner, _scope)
                || _scope._nativeObservationVersion != _version
                || !ReferenceEquals(_scope._pendingNativeObservation, _owner))
            {
                throw new GraphMutationRejectedException(
                    GraphMutationRejectionReason.StateInvariantViolation,
                    "The native scalar observation is not this frame's exact current pending loan.");
            }

            _scope.Validate(cancellationToken);
        }

        /// <inheritdoc />
        public void Dispose() => _scope.EndNativeObservation(_owner, _version);
    }

    /// <summary>Returns only the owning completion loan without closing or compensating its shared scope.</summary>
    internal readonly struct ProtectionCompletion : IDisposable
    {
        private readonly MySqlGraphMutationScope _scope;
        private readonly MySqlGraphNativeProtectionRead _read;

        public ProtectionCompletion(
            MySqlGraphMutationScope scope,
            MySqlGraphNativeProtectionRead read
        )
        {
            _scope = scope;
            _read = read;
        }

        /// <inheritdoc />
        public void Dispose() => _scope.EndProtectionRead(_read);
    }
}
