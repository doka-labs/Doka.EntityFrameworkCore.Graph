namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class MySqlGraphWriteProtection
{
    /// <summary>Creates a real unvalidated target inside the marker under a complete write-pause barrier.</summary>
    internal static ValueTask<MySqlGraphWriteProtection> BootstrapAsync<TGraphKey>(
        MySqlGraphMutationScope frame,
        GraphBinding binding,
        TGraphKey graphKey,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull => CreateAsync(
        frame,
        binding,
        GraphInstanceKey.Of(graphKey),
        binding,
        bootstrap: true,
        cancellationToken);

    /// <summary>Acquires complete current inspection barriers without creating a target or changing coverage.</summary>
    internal static async ValueTask<MaintenanceScope> InspectAsync<TGraphKey>(
        MySqlGraphMutationScope frame,
        GraphBinding binding,
        TGraphKey graphKey,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
    {
        var protection = await CreateAsync(
                frame,
                binding,
                GraphInstanceKey.Of(graphKey),
                binding,
                AcquisitionKind.Inspection,
                cancellationToken)
            .ConfigureAwait(false);

        return new MaintenanceScope(protection);
    }

    /// <summary>Acquires all requested feature sources under the guard selected before source observation.</summary>
    internal static async ValueTask<MaintenanceScope> InspectAsync<TGraphKey>(
        MySqlGraphMutationScope frame,
        GraphBinding binding,
        TGraphKey graphKey,
        IReadOnlyList<GraphSourceDescriptor> requiredSources,
        MySqlGraphNativeProofGuard? sourceGuard,
        CancellationToken cancellationToken,
        IReadOnlyList<GraphPrivateProofSchema.Binding>? privateStorage = null
    )
        where TGraphKey : notnull
    {
        var protection = await CreateAsync(
                frame,
                binding,
                GraphInstanceKey.Of(graphKey),
                binding,
                AcquisitionKind.Inspection,
                cancellationToken,
                sourceGuard,
                requiredSources,
                privateStorage)
            .ConfigureAwait(false);

        return new MaintenanceScope(protection);
    }

    /// <summary>Prepares the same declared source closure before allocating an owned rebuild target.</summary>
    internal static async ValueTask<MaintenanceScope> AcquireRebuildAsync<TGraphKey>(
        MySqlGraphMutationScope frame,
        GraphBinding binding,
        TGraphKey graphKey,
        IReadOnlyList<GraphSourceDescriptor> requiredSources,
        MySqlGraphNativeProofGuard? sourceGuard,
        CancellationToken cancellationToken,
        IReadOnlyList<GraphPrivateProofSchema.Binding>? privateStorage = null
    )
        where TGraphKey : notnull
    {
        var protection = await CreateAsync(
                frame,
                binding,
                GraphInstanceKey.Of(graphKey),
                binding,
                AcquisitionKind.Rebuild,
                cancellationToken,
                sourceGuard,
                requiredSources,
                privateStorage)
            .ConfigureAwait(false);

        return new MaintenanceScope(protection);
    }

    /// <summary>Rejects a stale handle or an attempt to attach it to a different immutable operation.</summary>
    internal void RequireOperation(
        object operation
    )
    {
        Validate();

        if (!ReferenceEquals(_operation, operation))
        {
            throw new InvalidOperationException("The native protection belongs to another logical operation.");
        }
    }

    /// <summary>Records possible dispatch before issuing any original, compact or derived DML.</summary>
    internal void BeforeEffect()
    {
        Validate();

        if (_acquisitionKind is AcquisitionKind.Inspection or AcquisitionKind.Rebuild or AcquisitionKind.Online)
        {
            _maintenanceEffectVersion = checked(_maintenanceEffectVersion + 1);
        }

        _boundary.RecordPossibleEffect();
    }

    /// <summary>
    /// Invalidates the ended operation and reports whether its actual native barriers survived compensation.
    /// </summary>
    internal MySqlGraphProtectionRollback ReconcileRollback()
    {
        _invalidated = true;

        if (!ReferenceEquals(_boundary, Frame.Boundary)
            || !_boundary.HasQualifiedRollbackMarker
            || !_boundary.MarkerRolledBack
            || !_boundary.MarkerReleased
            || !_boundary.FinalIdentityVerified
            || _boundary.FinalTransactionActive is not true
            || _boundary.CleanupFailures.Count != 0)
        {
            return MySqlGraphProtectionRollback.Unverified;
        }

        // WHY: InnoDB retains acquired locks after ROLLBACK TO, but inserted header/target rows are
        // undone. Their vanished anchor can never be represented by a reusable protected handle.
        return _generationState?.BootstrapChangedState is true
            ? MySqlGraphProtectionRollback.BootstrapStateLost
            : MySqlGraphProtectionRollback.NativeLocksRetained;
    }
}
