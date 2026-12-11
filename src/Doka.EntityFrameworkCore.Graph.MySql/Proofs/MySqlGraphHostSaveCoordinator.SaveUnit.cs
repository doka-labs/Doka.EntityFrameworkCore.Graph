namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphHostSaveCoordinator
{
    /// <summary>Owns only this save's actual plan, protection, attempt and provisional native journal.</summary>
    private sealed partial class SaveUnit
        : IMySqlGraphMutationUnit<int>, IMySqlGraphHostSaveUnit, IDisposable
    {
        private readonly Dictionary<GraphModelDescriptor, GraphBinding> _bindings;
        private readonly List<MySqlGraphFeatureProtection.DomainResolution> _domainResolutions;
        private readonly Dictionary<GraphHostMutationPlan.EntrySnapshot, Effect> _effectByEntry;
        private readonly List<Effect> _effects;
        private readonly List<Excluded> _excluded;
        private readonly List<Observation> _observations;
        private readonly List<MySqlGraphHostDomainProtection.OwnerAbsence> _ownerAbsences;
        private readonly GraphHostMutationPlan _plan;
        private readonly List<GraphHostMutationPlan.DomainSnapshot> _resolvedInputs;
        private readonly Func<CancellationToken, Task<int>> _saveChanges;
        private MySqlGraphAdjacencyHostSave? _adjacency;
        private GraphHostProofSaveAttempt? _attempt;
        private MySqlGraphHostProofAuthority? _authority;
        private bool _disposed;
        private MySqlGraphNativeProofGuard? _guard;
        private NativeSaveOwner? _owner;
        private MySqlGraphHostProofAuthority.Participation? _participation;
        private bool _participationBound;
        private bool _proofProtected;
        private long _reservedResolved;
        private MySqlGraphRuntimeFacts? _runtime;
        private MySqlGraphMutationScope? _scope;
        private GraphHostProofScopeState? _state;

        public SaveUnit(
            GraphHostMutationPlan plan,
            Func<CancellationToken, Task<int>> saveChanges
        )
        {
            _plan = plan;
            _saveChanges = saveChanges;
            _bindings = new Dictionary<GraphModelDescriptor, GraphBinding>(ReferenceEqualityComparer.Instance);
            _observations = [];
            _effects = [];
            _ownerAbsences = [];
            _excluded = [];
            _domainResolutions = [];
            _resolvedInputs = [];
            _effectByEntry =
                new Dictionary<GraphHostMutationPlan.EntrySnapshot, Effect>(ReferenceEqualityComparer.Instance);
        }

        public bool HasSelectedWrites => _plan.HasSelectedWrites;

        /// <inheritdoc />
        public GraphBinding Binding => field ??= _plan.HasSelectedWrites
            ? Bind(
                _plan.Domains.Count != 0
                    ? _plan.Domains[0].Binding.Definition
                    : _plan
                        .Entries
                        .SelectMany(entry => entry.AdjacencyBindings)
                        .First()
                        .Definition)
            : FindGroup(_plan.Rental.Context)
                ?.Scope.Binding
            ?? throw new InvalidOperationException("An unselected borrowed save requires its real active frame.");

        /// <inheritdoc />
        public GraphExecutionScope Execution => _plan.Execution;

        private sealed record Excluded(
            Effect Effect,
            GraphHostReadDomainBinding Binding
        );

        private sealed record Observation(
            GraphHostMutationPlan.DomainSnapshot Input,
            MySqlGraphNativeProofGuard.Observation Proof
        );
    }
}
