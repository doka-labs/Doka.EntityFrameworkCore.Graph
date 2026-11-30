namespace Doka.EntityFrameworkCore.Graph.MySql;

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
                var cleanup = GraphReadCleanup.Capture(protection, null);

                if (cleanup is not null)
                {
                    frame.Boundary.RecordCleanup(cleanup);
                }
            }

            GraphReadCleanup.Throw(primary);

            throw;
        }
    }

    /// <summary>Validates complete frame admission before creating any protection-owned witnesses.</summary>
    private static void ValidateAcquisition(
        MySqlGraphMutationScope frame,
        GraphBinding binding,
        GraphInstanceKey graphKey,
        AcquisitionKind acquisitionKind,
        MySqlGraphNativeProofGuard? sourceGuard,
        IReadOnlyList<GraphSourceDescriptor>? selected,
        CancellationToken cancellationToken
    )
    {
        if (selected is not null)
        {
            foreach (var property in selected)
            {
                _ = GraphSourceScope.Resolve(binding.Descriptor, property);
            }
        }

        frame.Validate(cancellationToken);
        binding.ValidateReferenceAddress();

        if ((sourceGuard is null
                && acquisitionKind is not AcquisitionKind.Host
                && !ReferenceEquals(binding, frame.Binding))
            || !ReferenceEquals(binding.Context, frame.Lease.Context)
            || !binding.Descriptor.GraphKeyType.IsInstanceOfType(graphKey.UntypedValue))
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.InvalidRequest,
                "The protected operation does not belong to the frame's complete graph binding.");
        }

        if (sourceGuard is not null)
        {
            if (binding.Descriptor.HostReadProofs.Count == 0)
            {
                throw Unsupported("A guarded source path requires its actual declared Host proof closure.");
            }

            // WHY: This consumes admission already captured by B. It never registers a new
            // definition or widens the closed native envelope after source effects.
            frame.RequireHostBinding(binding);
        }
    }

    /// <summary>Checks source selection once for admission and current decoder preparation.</summary>
    private static bool RequiresProtectedSource(
        GraphSourceDescriptor source,
        IReadOnlyList<GraphSourceDescriptor>? selected
    ) => source.Kind is GraphSourceKind.Instance
            or GraphSourceKind.Node
            or GraphSourceKind.HostNode
            or GraphSourceKind.Edge
        || selected?.Contains(source) is true;

    /// <summary>Admits one source and returns only its already captured optional Host-proof authority.</summary>
    private MySqlGraphNativeProofGuard? PrepareSourceWitness(
        GraphSourceDescriptor source,
        MySqlGraphPrivateProofInitializationScope? initialization
    )
    {
        if (initialization is not null)
        {
            initialization.RequireCurrent(Frame, _binding);
            _ = MySqlGraphWriterSourceQuery.InspectShape(_binding, source);
        }
        else if (_sourceGuard is null)
        {
            MySqlGraphWriterSourceQuery.ValidateShape(source);
        }
        else
        {
            _ = MySqlGraphWriterSourceQuery.InspectShape(_binding, source);

            if (Descriptor.HostReadProofs.Any(proof =>
                proof.SourcePaths.Contains(source.Path, StringComparer.Ordinal)
                || ReferenceEquals(proof.OwnerSource, source)))
            {
                return _sourceGuard;
            }
        }

        return null;
    }

    /// <summary>Selects the exact auxiliary physical closure without starting another async state machine.</summary>
    private GraphSourceDescriptor[]? SelectPhysicalSources(
        IReadOnlyList<GraphSourceDescriptor>? selected
    )
    {
        if (selected?.Any(source => GraphSourceScope.IsAuxiliary(source.Kind)) is not true)
        {
            return null;
        }

        return Descriptor
            .Sources
            .Where(source => RequiresProtectedSource(source, selected))

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();
    }

    /// <summary>Checks retained decoder compatibility before allocating a bootstrap or rebuild target.</summary>
    private ValueTask PrepareTargetAsync(
        AcquisitionKind acquisitionKind,
        CancellationToken cancellationToken
    )
    {
        if (acquisitionKind is AcquisitionKind.Rebuild
            && GenerationState.ObservedGenerations is { } observations
            && observations.Any(observation => observation.Generation == 0 || !observation.ShapeMatches))
        {
            throw Unsupported("A retained incompatible decoder requires its coordinated mapping migration.");
        }

        return GenerationState.AllocateTargetAsync(cancellationToken);
    }

    private ValueTask PrepareProofStorageAsync(
        GraphPrivateProofSchema.Binding expected,
        CancellationToken cancellationToken
    ) => ProofStorages.PrepareAsync(expected, cancellationToken);

    private ProofStorage RequireProofStorage(
        GraphPrivateProofSchema.Binding expected
    ) => ProofStorages.Require(expected);

    private ValueTask RequireRangeIsolationAsync(
        CancellationToken cancellationToken
    ) => RequireRangeIsolationAsync(Frame, _binding, cancellationToken);

    /// <summary>Checks the existing qualified native range-isolation contract on a borrowed frame.</summary>
    internal static async ValueTask RequireRangeIsolationAsync(
        MySqlGraphMutationScope scope,
        GraphBinding binding,
        CancellationToken cancellationToken
    )
    {
        var transaction = scope.Lease.Connection.CurrentTransaction?.GetDbTransaction();

        if (transaction is not MySqlTransaction
            || transaction.IsolationLevel is not (IsolationLevel.RepeatableRead
                or IsolationLevel.Unspecified
                or IsolationLevel.Snapshot))
        {
            throw Unsupported(
                "This native absence-protection route requires the qualified RepeatableRead transaction.");
        }

        // WHY: The pinned native driver issues SET TRANSACTION REPEATABLE READ for Unspecified
        // and Snapshot too. Its transaction property retains the requested enum, unlike that SQL.
        // A mutable session default is not evidence of the already-started transaction's isolation.
        var state = await MySqlGraphRuntimeFacts
            .ReadTransactionStateAsync(
                scope.Lease,
                scope.Execution,
                cancellationToken)
            .ConfigureAwait(false);

        binding.ReferenceProvider.ValidateExecutionAddress(
            binding.ReferenceDomain.StoreAddress,
            scope.Lease.NativeConnection,
            state.Database);

        if (!state.Active)
        {
            throw Unsupported("The native range barrier requires the active original Host transaction.");
        }

        scope.Validate(cancellationToken);
    }

    /// <summary>Revalidates final instance participation before publishing a structural Host transition.</summary>
    internal ValueTask RequireHostInstanceAsync(
        CancellationToken cancellationToken
    )
    {
        Validate();

        if (_acquisitionKind is not AcquisitionKind.Host)
        {
            throw Invariant("Final Host instance verification requires the actual Host transition.");
        }

        return RequireGraphAsync(cancellationToken, SourceCapturePhase.CurrentReadback);
    }

    private async ValueTask RequireGraphAsync(
        CancellationToken cancellationToken,
        SourceCapturePhase phase = SourceCapturePhase.BeforeSource,
        MySqlGraphPendingInstance? pendingInstance = null
    )
    {
        var declared = false;
        var found = false;

        // WHY: RequireGraphAsync walks Descriptor.Sources in stored order, completing each native operation before
        // advancing.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < Descriptor.Sources.Count; index++)
        {
            var source = Descriptor.Sources[index];

            if (source.Kind is not GraphSourceKind.Instance)
            {
                continue;
            }

            declared = true;

            if (SourceWitnesses.TryRequireGuardedRead(source) is not null)
            {
                var captured = await CaptureRootAsync(
                        source,
                        SourceWitnesses.BindScope(source, MySqlGraphWriterLock.Share),
                        phase,
                        cancellationToken)
                    .ConfigureAwait(false);

                found |= captured is not null;

                continue;
            }

            using var root = SourceWitnesses.BindScope(source, MySqlGraphWriterLock.Share);

            using var rows = await root
                .ReadAsync(Frame.Execution, 1, cancellationToken)
                .ConfigureAwait(false);

            found |= rows is { Count: > 0 };
        }

        if (declared && !found)
        {
            if (pendingInstance is null
                || phase is not SourceCapturePhase.BeforeSource)
            {
                throw new GraphReferenceException(
                    GraphReferenceRole.Graph,
                    "The required graph instance is absent from its protected current population.");
            }

            // WHY: All native empty ranges are already protected. Only this exact frozen Added owner
            // can defer before-existence; publication still requires the real owner after genuine EF persistence.
            pendingInstance.Validate(_binding, GraphKey);
        }
    }

    private async ValueTask LockPhysicalScopesAsync(
        CancellationToken cancellationToken
    )
    {
        // WHY: This physical scan deliberately has no participation/global predicate. Presently
        // excluded rows and empty ranges are part of the barrier before ordinary EF current reads.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < Descriptor.Sources.Count; index++)
        {
            var source = Descriptor.Sources[index];

            if (source.Kind is not (GraphSourceKind.Instance
                or GraphSourceKind.Node
                or GraphSourceKind.HostNode
                or GraphSourceKind.Edge))
            {
                continue;
            }

            await SourceWitnesses
                .EnsureScopeAsync(source, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private async ValueTask PrepareCanonicalPrincipalsAsync(
        GraphSourceDescriptor[]? selected,
        CancellationToken cancellationToken
    )
    {
        if (selected is null)
        {
            return;
        }

        foreach (var dependent in selected)
        {
            RequireDeclaredSource(dependent);

            foreach (var endpoint in Endpoints(dependent))
            {
                if (endpoint.PrincipalSourcePath is null
                    || _canonicalPrincipals?.Any(read =>
                        ReferenceEquals(read.Dependent, dependent) && ReferenceEquals(read.Endpoint, endpoint)) is true)
                {
                    continue;
                }

                var read = await CanonicalPrincipalRead
                    .BindAsync(this, dependent, endpoint, cancellationToken)
                    .ConfigureAwait(false);

                Frame.Execution.Retain(1);

                try
                {
                    (_canonicalPrincipals ??= []).Add(read);
                }
                catch (Exception primary)
                {
                    GraphReadCleanup.Throw(
                        MySqlGraphMutationCleanup.Release(
                            Frame.Boundary,
                            Frame.Execution,
                            1,
                            primary));

                    throw;
                }
            }
        }

        static IEnumerable<GraphKeyDescriptor> Endpoints(
            GraphSourceDescriptor source
        )
        {
            if (source.SourceKey is { } first)
            {
                yield return first;
            }

            if (source.TargetKey is { } second)
            {
                yield return second;
            }

            // WHY: Yield role key bindings in captured source-role order after the direct endpoint key bindings.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var roleIndex = 0; roleIndex < source.Roles.Count; roleIndex++)
            {
                var role = source.Roles[roleIndex];

                if (role.KeyBinding is { } key)
                {
                    yield return key;
                }
            }
        }
    }
}
