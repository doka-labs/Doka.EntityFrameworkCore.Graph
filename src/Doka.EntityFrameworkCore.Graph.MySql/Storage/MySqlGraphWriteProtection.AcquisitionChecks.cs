namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphWriteProtection
{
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
    private Task PrepareTargetAsync(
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

    private Task PrepareProofStorageAsync(
        GraphPrivateProofSchema.Binding expected,
        CancellationToken cancellationToken
    ) => ProofStorages.PrepareAsync(expected, cancellationToken);

    private ProofStorage RequireProofStorage(
        GraphPrivateProofSchema.Binding expected
    ) => ProofStorages.Require(expected);

    private Task RequireRangeIsolationAsync(
        CancellationToken cancellationToken
    )
    {
        var initial = _acquisitionKind is AcquisitionKind.Inspection
            && _sourceGuard is null
            && Frame.LocalScopeOwner is null;

        return RequireRangeIsolationAsync(
            Frame,
            _binding,
            cancellationToken,
            initial
                ? Frame.Journal
                : null,
            initial && Frame.BatchSourceInventory);
    }

    /// <summary>Checks the existing qualified native range-isolation contract on a borrowed frame.</summary>
    internal static async Task RequireRangeIsolationAsync(
        MySqlGraphMutationScope scope,
        GraphBinding binding,
        CancellationToken cancellationToken,
        MySqlGraphJournalLease? journal = null,
        bool batchSourceInventory = false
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
        // WHY: Journal admission already owns the metadata locks. Ordinary groups take
        // them inside the inventory command. Both require a fresh activity result first.
        if ((batchSourceInventory || journal is { Definition.IsMySql: false })
            && await scope
                .GetNativeTableFactsCache()
                .ObserveSourcesAsync(journal, cancellationToken, binding)
                .ConfigureAwait(false))
        {
            return;
        }

        var state = await MySqlGraphRuntimeFacts
            .ReadTransactionStateAsync(
                scope.Lease,
                scope.Execution,
                cancellationToken)
            .ConfigureAwait(false);

        ValidateRangeState(scope, binding, state, cancellationToken);
    }

    /// <summary>Applies identical range requirements to standalone and batched native observations.</summary>
    internal static void ValidateRangeState(
        MySqlGraphMutationScope scope,
        GraphBinding binding,
        (bool Active, string? Database) state,
        CancellationToken cancellationToken
    )
    {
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
    internal Task RequireHostInstanceAsync(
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

    private async Task RequireGraphAsync(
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

    private async Task LockPhysicalScopesAsync(
        CancellationToken cancellationToken
    )
    {
        var share = _acquisitionKind is AcquisitionKind.Local or AcquisitionKind.Inspection
            && _sourceGuard is null
            && GraphKey.UntypedValue is long or int or Guid or string;

        // WHY: A coordinated Host child uses the same frame and transaction as the group inspection.
        // The Host still acquires its own current row images and participation checks. It cannot
        // lend its shorter-lived envelope to other operations.
        var host = _acquisitionKind is AcquisitionKind.Host
            && _sourceGuard is null
            && GraphKey.UntypedValue is long or int or Guid or string
            && Frame.Execution.RemainingTransitions is null
            && Frame.Execution.RemainingRetainedRecords is null
            && Frame.Execution.Observations is null
            && Frame.LocalScopeOwner is { _acquisitionKind: AcquisitionKind.Inspection };

        var previous = host || (share && _acquisitionKind is AcquisitionKind.Local)
            ? Frame.LocalScopeOwner
            : null;

        // WHY: The journal's triggers serialize source DML on the instance row. Acquire that
        // entire native range first, regardless of model declaration order. The regular loop
        // reuses the completed instance receipt. Children can only borrow a completed barrier.
        var journal = share && _acquisitionKind is AcquisitionKind.Inspection && Frame.LocalScopeOwner is null
            ? Frame.Journal
            : null;

        if (journal is not null)
        {
            if (!Equals(GraphKey.UntypedValue, journal.GraphKey))
            {
                throw Invariant("The journal belongs to another graph instance.");
            }

            if (journal.Definition.IsMySql)
            {
                // WHY: MySQL qualifies activity with its own savepoint protocol before this read.
                await Frame
                    .GetNativeTableFactsCache()
                    .ObserveSourcesAsync(journal, cancellationToken)
                    .ConfigureAwait(false);
            }

            var instance = Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.Instance);
            await SourceWitnesses
                .EnsureScopeAsync(instance, cancellationToken)
                .ConfigureAwait(false);

            journal.Validate(Frame);
        }

        // WHY: Uncovered ranges deliberately have no participation/global predicate. Presently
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

            if (previous is { _disposed: false, _invalidated: false }
                && Equals(previous.GraphKey.UntypedValue, GraphKey.UntypedValue)
                && ReferenceEquals(previous._binding, _binding)
                && SourceWitnesses.TryBorrowScope(previous, source))
            {
                continue;
            }

            await SourceWitnesses
                .EnsureScopeAsync(source, cancellationToken, journal)
                .ConfigureAwait(false);
        }

        if (share && Frame.LocalScopeOwner is null)
        {
            // WHY: The group inspection and children can carry separate immutable instances of the same key.
            // One retained owner bounds the memo. Row images remain local to each child until reconciliation.
            Frame.LocalScopeOwner = this;
        }
    }

    private async Task PrepareCanonicalPrincipalsAsync(
        GraphSourceDescriptor[]? selected,
        CancellationToken cancellationToken
    )
    {
        // WHY: Without an explicit source selection, a private proof address that reads an endpoint coordinate from
        // its referenced principal still needs that principal bound under this acquisition's barriers.
        selected ??= PrivateProofPrincipalOwners(Descriptor);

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

        static GraphSourceDescriptor[]? PrivateProofPrincipalOwners(
            GraphModelDescriptor descriptor
        )
        {
            var owners = descriptor
                .Sources
                .Where(source => source.PrivateProofs is not null
                    && Endpoints(source)
                        .Any(endpoint => endpoint.PrincipalSourcePath is not null))
                .ToArray();

            return owners.Length == 0
                ? null
                : owners;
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
