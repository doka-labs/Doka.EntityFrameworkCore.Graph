namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphAdjacencyRebuild
{
    // WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls):
    // a synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
    // allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
    private abstract class Unit<TGraphKey, T> : IMySqlGraphMutationUnit<T>, IDisposable
        where TGraphKey : notnull
    {
        protected readonly GraphMutationBinding<TGraphKey> Request;
        private MySqlGraphWriteProtection.MaintenanceScope? _acquisition;
        private MySqlGraphWriteProtection.GenerationProtection.HeaderObservation? _before;
        private MySqlGraphMutationBoundary? _boundary;
        private MySqlGraphMutationTable? _header;
        private Dictionary<IProperty, object?>? _headerIdentity;
        private MySqlGraphWriteProtection? _protection;
        private MySqlGraphRuntimeFacts? _runtime;

        protected Unit(
            GraphMutationBinding<TGraphKey> request,
            GraphExecutionScope? execution,
            CancellationToken cancellationToken
        )
        {
            Request = request;
            Execution = execution ?? new GraphExecutionScope(request.Options, cancellationToken);
        }

        protected MySqlGraphNativeProofGuard? SourceGuard { get; private set; }

        protected IReadOnlyList<GraphPrivateProofSchema.Binding>? PrivateStorage { get; private set; }

        public void Dispose()
        {
            var acquisition = _acquisition;
            _acquisition = null;
            var proofs = SourceGuard;
            SourceGuard = null;
            var failure = GraphReadCleanup.Capture(proofs, null);
            var cleanup = GraphReadCleanup.Capture(acquisition, null);

            if (cleanup is not null)
            {
                failure = _boundary is { } boundary
                    ? MySqlGraphMutationCleanup.Append(boundary, failure, cleanup)
                    : GraphReadCleanup.Combine(failure, cleanup);
            }

            GraphReadCleanup.Throw(failure);
        }

        public GraphBinding Binding => Request.HostBinding;
        public GraphExecutionScope Execution { get; }

        public abstract ValueTask<T> ExecuteAsync(
            MySqlGraphMutationScope scope,
            CancellationToken cancellationToken
        );

        public ValueTask QuiesceAsync(
            Exception? primary
        ) => ValueTask.CompletedTask;

        // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
        // async helper would allocate that helper's state machine on every suspending call.
        public async ValueTask<MySqlGraphMutationReconciliation> ReconcileRollbackAsync(
            MySqlGraphMutationScope scope,
            MySqlGraphMutationBoundary boundary,
            MySqlGraphMutationWitness witness,
            CancellationToken cleanupCancellationToken
        )
        {
            witness.RequireFor(scope);

            if (_runtime is { } runtime
                && MySqlGraphMutationBoundaryRunner.IsQualifiedNativeHostAbort(scope, boundary, witness, runtime))
            {
                return MySqlGraphMutationReconciliation.NativeHostAborted;
            }

            var proof = SourceGuard is null
                ? MySqlGraphMutationReconciliation.NoTouchedState
                : await SourceGuard
                    .ReconcileRollbackAsync(scope, boundary, witness, cleanupCancellationToken)
                    .ConfigureAwait(false);

            if (!witness.Active
                || witness.AddressFailure is not null
                || _acquisition is null
                || proof is MySqlGraphMutationReconciliation.Unverified)
            {
                return MySqlGraphMutationReconciliation.Unverified;
            }

            if (!boundary.EffectsMayHaveDispatched)
            {
                return MySqlGraphMutationReconciliation.NoTouchedState;
            }

            if (!boundary.HasQualifiedRollbackMarker
                || !boundary.MarkerRolledBack
                || !boundary.MarkerReleased
                || boundary.CleanupFailures.Count != 0
                || _header is null
                || _headerIdentity is null
                || _before is null)
            {
                return MySqlGraphMutationReconciliation.Unverified;
            }

            List<MySqlGraphParameter> parameters = [];
            var values = _before.CreatedHere
                ? _headerIdentity
                : Snapshot(_before.BeforeValues);

            var sql = $$"""
                SELECT COUNT(*) FROM {{_header.Address}} WHERE {{_header.Match(values, parameters)}}
                """;

            RelationalDataReader? reader = null;
            Exception? failure = null;
            var matched = -1L;

            try
            {
                reader = await MySqlGraphCommand
                    .ReadCleanupAsync(scope.Lease, sql, parameters, cleanupCancellationToken)
                    .ConfigureAwait(false);

                if (!await reader
                    .DbDataReader
                    .ReadAsync(cleanupCancellationToken)
                    .ConfigureAwait(false))
                {
                    throw Invalid("The cleanup header observation returned no native evidence.");
                }

                matched = reader.DbDataReader.GetInt64(0);

                if (await reader
                    .DbDataReader
                    .ReadAsync(cleanupCancellationToken)
                    .ConfigureAwait(false))
                {
                    throw Invalid("The cleanup header observation returned ambiguous native evidence.");
                }
            }
            catch (Exception primary)
            {
                failure = primary;
            }

            failure = await MySqlGraphMutationCleanup
                .DisposeAsync(boundary, reader, failure)
                .ConfigureAwait(false);

            GraphReadCleanup.Throw(failure);
            _ = (_protection ?? throw Invalid("The actual maintenance protection is unavailable."))
                .ReconcileRollback();

            return matched
                == (_before.CreatedHere
                    ? 0
                    : 1)
                    ? MySqlGraphMutationReconciliation.ProtectedPrefixRestored
                    : MySqlGraphMutationReconciliation.Unverified;
        }

        public void Complete(
            MySqlGraphMutationScope scope
        ) => SourceGuard?.Complete(scope);

        public ValueTask DisposeAsync()
        {
            Dispose();

            return ValueTask.CompletedTask;
        }

        protected async ValueTask<IReadOnlyList<GraphSourceDescriptor>> PrepareAsync(
            MySqlGraphMutationScope scope,
            GraphValidationAreas areas,
            CancellationToken cancellationToken
        )
        {
            _boundary = scope.Boundary;
            _runtime = await scope
                .GetRuntimeFactsAsync(cancellationToken)
                .ConfigureAwait(false);

            var values = (areas & GraphValidationAreas.ConfiguredValues) != 0
                ? MySqlGraphFeatureSource.RequiredSources(Binding.Descriptor)
                : Array.Empty<GraphSourceDescriptor>();

            var proofs = (areas & GraphValidationAreas.VersionProofs) != 0
                ? GraphPrivateProofSchema.RequiredSources(Binding.Descriptor)
                : Array.Empty<GraphSourceDescriptor>();

            var required = true switch
            {
                _ when values.Count == 0 => proofs,
                _ when proofs.Count == 0 => values,
                _ => Binding
                    .Descriptor
                    .Sources
                    .Where(source => values.Contains(source) || proofs.Contains(source))
                    .ToArray(),
            };

            if ((areas & GraphValidationAreas.VersionProofs) != 0)
            {
                List<GraphPrivateProofSchema.Binding>? storage = null;

                // WHY: PrepareAsync appends Binding.Descriptor.Sources entries directly in their existing traversal
                // order.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var index = 0; index < Binding.Descriptor.Sources.Count; index++)
                {
                    var source = Binding.Descriptor.Sources[index];

                    if (source.PrivateProofs is not null)
                    {
                        (storage ??= []).Add(GraphPrivateProofSchema.Bind(Binding.Descriptor, source));
                    }
                }

                if (Binding.Descriptor.PrivateInstanceProofs is not null)
                {
                    (storage ??= []).Add(GraphPrivateProofSchema.Bind(Binding.Descriptor, null));
                }

                PrivateStorage = storage;
            }

            await RequireDeclaredColumnsAsync(scope, Binding, required, cancellationToken)
                .ConfigureAwait(false);

            if (Binding.Descriptor.HostReadProofs.Count != 0)
            {
                var graphKey = GraphInstanceKey.Of(Request.Graph.Key);
                var requests =
                    new MySqlGraphHostDomainProtection.DomainRequest[Binding.Descriptor.HostReadProofs.Count];

                for (var index = 0; index < requests.Length; index++)
                {
                    requests[index] = new MySqlGraphHostDomainProtection.DomainRequest(
                        Binding,
                        Binding.Descriptor.HostReadProofs[index],
                        graphKey,
                        []);
                }

                SourceGuard = new MySqlGraphNativeProofGuard(scope);
                await SourceGuard
                    .ProtectAsync(requests, cancellationToken)
                    .ConfigureAwait(false);
            }

            return required;
        }

        protected async Task FinishSourcesAsync(
            CancellationToken cancellationToken
        )
        {
            if (SourceGuard is not null)
            {
                // WHY: Derived target writes do not mutate Host participation. Keep all original
                // before-pages admissible until every requested pass and candidate scan has ended.
                SourceGuard.SealSourceBefore();
                await SourceGuard
                    .VerifyUnchangedAsync(cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        protected void RememberAcquisition(
            MySqlGraphWriteProtection.MaintenanceScope acquisition
        )
        {
            _acquisition = acquisition;
            _protection = acquisition.Protection;

            if (Request.Descriptor.Adjacency is not null)
            {
                _header = acquisition.Protection.Table(GraphAdjacencyTableRole.Scope);
                _headerIdentity = acquisition.Protection.ScopeValues(_header);
                _before = acquisition.Header;
            }
        }
    }
}
