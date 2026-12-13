namespace Doka.EntityFrameworkCore.Graph;

// WHY: Release awaits owned asynchronous resources, such as readers, enumerators, sessions or cleanup commands, and
// keeps original and cleanup failures in order; a synchronous Dispose would have to block on that work, so the type
// offers only DisposeAsync.
// WHY: This type exchanges mapped column values, which carry the CLR types of different EF Core properties; EF Core and
// ADO.NET accept them only as object.
/// <summary>Owns selected native before/after images until the original coordinated Host boundary completes.</summary>
internal sealed partial class GraphRelationalHostSaveWork : IAsyncDisposable, IGraphHostAdjacencyPreparation,
    IGraphHostAdjacencyPublication
{
    private readonly Dictionary<GraphHostMutationPlan.EntrySnapshot, List<GraphHostMutationPlan.DomainSnapshot>>
        _domains;

    private readonly List<Effect> _effects;
    private readonly GraphRelationalMutationExecutor _executor;
    private readonly GraphHostMutationPlan _plan;
    private readonly GraphRelationalMutationStore _root;
    private readonly GraphRelationalHostSaveTargets _targets;

    private readonly GraphHostAdjacencyTransition _transition;
    private readonly List<View> _views;
    private GraphHostProofSaveAttempt? _attempt;
    private bool _disposed;
    private long _reserved;

    public GraphRelationalHostSaveWork(
        GraphHostMutationPlan plan,
        GraphRelationalHostSaveTargets targets,
        GraphRelationalMutationStore root,
        GraphRelationalMutationExecutor executor
    )
    {
        _plan = plan;
        _targets = targets;
        _root = root;
        _executor = executor;
        _transition = new GraphHostAdjacencyTransition();
        _views = [];
        _effects = [];
        _domains =
            new Dictionary<GraphHostMutationPlan.EntrySnapshot, List<GraphHostMutationPlan.DomainSnapshot>>(
                ReferenceEqualityComparer.Instance);
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        for (var index = _effects.Count - 1; index >= 0; index--)
        {
            var effect = _effects[index];
            Release(effect.Before);
            Release(effect.After);

            for (var selected = effect.Sources.Count - 1; selected >= 0; selected--)
            {
                Release(effect.Sources[selected].Before);
                Release(effect.Sources[selected].After);
            }
        }

        for (var index = _views.Count - 1; index >= 0; index--)
        {
            var parents = _views[index].AuxiliaryParents;

            for (var parent = parents.Count - 1; parent >= 0; parent--)
            {
                Release(parents[parent].Before);
            }

            Release(_views[index].Suspension);

            for (var incident = _views[index].IncidentOriginals.Count - 1; incident >= 0; incident--)
            {
                Release(
                    _views[index]
                        .IncidentOriginals[incident].Before);
            }

            for (var incident = _views[index].IncidentSets.Count - 1; incident >= 0; incident--)
            {
                var identities = _views[index]
                    .IncidentSets[incident];

                await ReleasePhysicalSetAsync(identities.After)
                    .ConfigureAwait(false);

                await ReleasePhysicalSetAsync(identities.Before)
                    .ConfigureAwait(false);
            }

            for (var tracked = _views[index].TrackedOriginals.Count - 1; tracked >= 0; tracked--)
            {
                var identities = _views[index]
                    .TrackedOriginals[tracked];

                await ReleasePhysicalSetAsync(identities.After)
                    .ConfigureAwait(false);

                await ReleasePhysicalSetAsync(identities.Before)
                    .ConfigureAwait(false);
            }

            var sources = _views[index].BeforeSources;

            for (var source = sources.Count - 1; source >= 0; source--)
            {
                try
                {
                    await sources[source]
                        .DisposeAsync()
                        .ConfigureAwait(false);
                }
                catch (Exception cleanup)
                {
                    _root.Boundary.RecordCleanup(cleanup);
                }
            }
        }

        _effects.Clear();
        _views.Clear();
        _domains.Clear();
        _plan.Execution.Release(_reserved);
        _reserved = 0;
    }

    private static GraphMutationRejectedException Invalid(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);

    private sealed class View
    {
        public View(
            GraphRelationalMutationStore store
        )
        {
            Store = store;
            AuxiliaryParents = [];
            BeforeSources = [];
            IncidentOriginals = [];
            IncidentSets = [];
            TrackedOriginals = [];
        }

        internal GraphRelationalMutationStore Store { get; }
        internal bool Broad { get; set; }
        internal bool Nonlocal { get; set; }
        internal bool ExistingInstance { get; set; }
        internal bool Changed { get; set; }
        internal bool HasIncidentTransitions { get; set; }
        internal GraphRelationalAdjacencyState.Suspension? Suspension { get; set; }
        internal List<AuxiliaryParent> AuxiliaryParents { get; }
        internal List<GraphRelationalHostSourceBefore> BeforeSources { get; }
        internal List<IncidentOriginal> IncidentOriginals { get; }
        internal List<IncidentIdentities> IncidentSets { get; }
        internal List<TrackedOriginalSet> TrackedOriginals { get; }
    }

    private sealed class Effect
    {
        public Effect(
            View view,
            GraphHostMutationPlan.EntrySnapshot entry
        )
        {
            View = view;
            Entry = entry;
            Sources = [];
        }

        internal View View { get; }
        internal GraphHostMutationPlan.EntrySnapshot Entry { get; }
        internal GraphRelationalMutationRow? Before { get; set; }
        internal GraphRelationalMutationRow? After { get; set; }
        internal bool BeforeRead { get; set; }
        internal bool Changed { get; set; }
        internal List<SourceEffect> Sources { get; }
    }

    private sealed class SourceEffect
    {
        public SourceEffect(
            GraphSourceDescriptor source,
            IReadOnlyDictionary<IProperty, IProperty> aliases
        )
        {
            Source = source;
            Aliases = aliases;
            AuxiliaryParents = [];
        }

        internal GraphSourceDescriptor Source { get; }
        internal IReadOnlyDictionary<IProperty, IProperty> Aliases { get; }
        internal GraphRelationalMutationRow? Before { get; set; }
        internal GraphRelationalMutationRow? After { get; set; }
        internal bool BeforeRead { get; set; }
        internal bool AfterRead { get; set; }
        internal GraphRelationalHostEdgeEffects.Reference? BeforeReference { get; set; }
        internal List<AuxiliaryParent> AuxiliaryParents { get; }
        internal bool Incident { get; set; }
        internal bool AdjacencyWithdrawn { get; set; }
        internal bool NodeAddressWithdrawn { get; set; }
    }
}
