namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Admits and acquires this operation's native protection phases under its existing frame.</summary>
internal sealed partial class MySqlGraphWriteProtection
{
    // WHY: This is an identity token whose owner type differs per caller; it is only compared by reference.
    private static async ValueTask<MySqlGraphWriteProtection> CreateAsync(
        MySqlGraphMutationScope frame,
        GraphBinding binding,
        GraphInstanceKey graphKey,
        object operation,
        bool bootstrap,
        CancellationToken cancellationToken
    ) => await CreateAsync(
            frame,
            binding,
            graphKey,
            operation,
            bootstrap
                ? AcquisitionKind.Bootstrap
                : AcquisitionKind.Local,
            cancellationToken)
        .ConfigureAwait(false);

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    // WHY: This is an identity token whose owner type differs per caller; it is only compared by reference.
    private static async ValueTask<MySqlGraphWriteProtection> CreateAsync(
        MySqlGraphMutationScope frame,
        GraphBinding binding,
        GraphInstanceKey graphKey,
        object operation,
        AcquisitionKind acquisitionKind,
        CancellationToken cancellationToken,
        MySqlGraphNativeProofGuard? sourceGuard = null,
        IReadOnlyList<GraphSourceDescriptor>? requiredSources = null,
        IReadOnlyList<GraphPrivateProofSchema.Binding>? privateStorage = null,
        Action<MySqlGraphWriteProtection>? acquired = null,
        MySqlGraphPrivateProofInitializationScope? initialization = null,
        MySqlGraphPendingInstance? pendingInstance = null
    )
    {
        var bootstrap = acquisitionKind is AcquisitionKind.Bootstrap or AcquisitionKind.Rebuild;
        var maintenance = acquisitionKind is AcquisitionKind.Inspection or AcquisitionKind.Rebuild;
        var selected = requiredSources?.ToArray();
        ValidateAcquisition(
            frame,
            binding,
            graphKey,
            acquisitionKind,
            sourceGuard,
            selected,
            cancellationToken);

        var protection = new MySqlGraphWriteProtection(
            frame,
            binding,
            graphKey,
            operation,
            acquisitionKind,
            sourceGuard,
            initialization);

        var transferred = false;

        try
        {
            if (acquired is not null)
            {
                acquired(protection);
                transferred = true;
            }

            await protection
                .RequireRangeIsolationAsync(cancellationToken)
                .ConfigureAwait(false);

            // WHY: Keep native awaits in the original owner state machine while admission remains a pure phase.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < protection.Descriptor.Sources.Count; index++)
            {
                var source = protection.Descriptor.Sources[index];

                if (RequiresProtectedSource(source, selected)
                    && protection.PrepareSourceWitness(source, initialization) is { } guard)
                {
                    var read = await guard
                        .OpenSourceReadAsync(protection, source, cancellationToken)
                        .ConfigureAwait(false);

                    protection.SourceWitnesses.RetainGuardedRead(source, read);
                }
            }

            if (protection.Descriptor.Adjacency is not null)
            {
                await protection
                    .GenerationState
                    .LockHeaderAsync(bootstrap, cancellationToken)
                    .ConfigureAwait(false);
            }

            if (bootstrap
                || maintenance
                || protection.Descriptor.Adjacency is null)
            {
                if (protection.SelectPhysicalSources(selected) is { } physical)
                {
                    protection._features = await MySqlGraphFeatureProtection
                        .AcquireAsync(frame, binding, graphKey, physical, cancellationToken)
                        .ConfigureAwait(false);
                }
                else
                {
                    await protection
                        .LockPhysicalScopesAsync(cancellationToken)
                        .ConfigureAwait(false);
                }
            }

            // WHY: Decoder preparation follows source declaration order without another async phase wrapper.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < protection.Descriptor.Sources.Count; index++)
            {
                var source = protection.Descriptor.Sources[index];

                if (RequiresProtectedSource(source, selected))
                {
                    await protection
                        .EnsureSourceReadBasisAsync(source, cancellationToken)
                        .ConfigureAwait(false);
                }
            }

            await protection
                .PrepareCanonicalPrincipalsAsync(selected, cancellationToken)
                .ConfigureAwait(false);

            privateStorage ??= MySqlGraphVersions.PrivateStorage(protection.Descriptor);

            // WHY: Missing and orphan rows require complete proof ranges before source inspection.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < privateStorage.Count; index++)
            {
                await protection
                    .PrepareProofStorageAsync(privateStorage[index], cancellationToken)
                    .ConfigureAwait(false);
            }

            if (pendingInstance is not null
                && acquisitionKind is not AcquisitionKind.Host)
            {
                throw Invariant("Pending graph existence belongs only to its actual coordinated Host acquisition.");
            }

            await protection
                .RequireGraphAsync(cancellationToken, pendingInstance: pendingInstance)
                .ConfigureAwait(false);

            if (bootstrap)
            {
                await protection
                    .PrepareTargetAsync(acquisitionKind, cancellationToken)
                    .ConfigureAwait(false);
            }

            protection.Validate();

            return protection;
        }
        catch (Exception primary)
        {
            if (!transferred)
            {
                RecordCleanup(frame, protection);
            }

            GraphReadCleanup.Throw(primary);

            throw;
        }
    }

    private static void RecordCleanup(
        MySqlGraphMutationScope frame,
        MySqlGraphWriteProtection protection
    )
    {
        var cleanup = GraphReadCleanup.Capture(protection, null);

        if (cleanup is not null)
        {
            frame.Boundary.RecordCleanup(cleanup);
        }
    }
}
