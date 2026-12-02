namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: This type exchanges mapped column values, which carry the CLR types of different EF Core properties; EF Core and
// ADO.NET accept them only as object.
/// <summary>Maintains only actual affected originals around one admitted Host persistence step.</summary>
/// <remarks>All retained generation/source witnesses borrow the existing outer mutation frame.</remarks>
internal sealed partial class MySqlGraphAdjacencyHostSave : IDisposable, IGraphHostAdjacencyPreparation,
    IGraphHostAdjacencyPublication
{
    private readonly Func<GraphModelDescriptor, GraphBinding> _bind;
    private readonly bool _captureDirect;
    private readonly List<Envelope> _envelopes = [];
    private readonly List<MySqlGraphWriteProtection> _initializations = [];

    private readonly Dictionary<(GraphHostMutationPlan.EntrySnapshot, GraphHostAdjacencyBinding),
        IReadOnlyList<GraphInstanceKey>> _inputDomains = [];

    private readonly List<NodeBirth> _nodeBirths = [];
    private readonly List<Original> _originals = [];
    private readonly GraphHostMutationPlan _plan;
    private readonly List<MySqlGraphFeatureProtection.DomainResolution> _resolutions = [];
    private readonly MySqlGraphMutationScope _scope;
    private readonly GraphHostAdjacencyTransition _transition = new();
    private GraphHostProofSaveAttempt? _attempt;
    private bool _beforeComplete;
    private bool _disposed;
    private MySqlGraphNativeProofGuard? _guard;

    private Dictionary<(Envelope, GraphSourceDescriptor),
            MySqlGraphWriteProtection.LifecycleEvidence.NodeSourceBaseline>?
        _nodeBirthBaselines;

    private long _reserved;
    private List<(Envelope Envelope, MySqlGraphWriteProtection.ProtectedRow Node)>? _retiringNodes;

    internal MySqlGraphAdjacencyHostSave(
        MySqlGraphMutationScope scope,
        GraphHostMutationPlan plan,
        Func<GraphModelDescriptor, GraphBinding> bind
    )
    {
        _scope = scope;
        _plan = plan;
        _bind = bind;
        _captureDirect = MySqlGraphMutationGroup.Find(scope.Binding)
            ?.CaptureDirect is true;
    }

    /// <summary>Releases client witnesses after outer reconciliation; never releases Host locks or commits.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Exception? failure = null;

        for (var index = _envelopes.Count - 1; index >= 0; index--)
        {
            failure = GraphReadCleanup.Capture(_envelopes[index].Protection, failure);
        }

        for (var index = _initializations.Count - 1; index >= 0; index--)
        {
            failure = GraphReadCleanup.Capture(_initializations[index], failure);
        }

        for (var index = _resolutions.Count - 1; index >= 0; index--)
        {
            failure = GraphReadCleanup.Capture(_resolutions[index], failure);
        }

        _envelopes.Clear();
        _originals.Clear();
        _nodeBirths.Clear();
        _retiringNodes?.Clear();
        _nodeBirthBaselines?.Clear();
        _initializations.Clear();
        _resolutions.Clear();
        _inputDomains.Clear();
        failure = MySqlGraphMutationCleanup.Release(_scope.Boundary, _scope.Execution, _reserved, failure);
        _reserved = 0;
        GraphReadCleanup.Throw(failure);
    }

    private void Retain(
        long count
    )
    {
        _scope.Execution.Retain(count);
        _reserved = checked(_reserved + count);
    }

    private void Release(
        long count
    )
    {
        _scope.Execution.Release(count);
        _reserved -= count;
    }

    private static GraphMutationRejectedException Invalid(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);

    private sealed record Envelope(
        GraphBinding Binding,
        object?[] Parts,
        MySqlGraphWriteProtection Protection
    )
    {
        internal bool VerifyInstance { get; set; }
        internal HashSet<RowIdentity> Before { get; } = [];
        internal Dictionary<RowIdentity, IMySqlGraphHostEdgeBefore>? DirectBefore { get; set; }
        internal HashSet<GraphSourceDescriptor> DependentSources { get; } = [];
    }

    private sealed record NodeBirth(
        GraphHostMutationPlan.EntrySnapshot Entry,
        GraphHostAdjacencyBinding Selected,
        Envelope Envelope,
        MySqlGraphWriteProtection.LifecycleEvidence.NodeAbsence? Absence,
        MySqlGraphWriteProtection.LifecycleEvidence.NodeSourceBaseline? Baseline
    );

    private sealed record Original(
        Envelope Envelope,
        MySqlGraphWriteProtection.ProtectedRow Row,
        Dictionary<IProperty, object?> Address
    );

    /// <summary>Retains the actual Host envelope and decoder occurrence around the shared stored-row key.</summary>

    // WHY: HashSet<RowIdentity> and Dictionary<RowIdentity, ...> compare rows by this value.
    // ReSharper disable once NotAccessedPositionalProperty.Local
    private sealed record RowIdentity(MySqlGraphStoredRowIdentity Identity)
    {
        internal static RowIdentity Create(
            Envelope envelope,
            GraphSourceDescriptor source,
            MySqlGraphWriteProtection.ProtectedRow row
        )
        {
            var definition = envelope.Binding.Descriptor;
            var slot = definition.Adjacency is { } adjacency
                ? adjacency.Originals.Single(value =>
                        value.SourcePaths.Contains(source.Path, StringComparer.Ordinal))
                    .Slot
                : definition
                    .Sources
                    .ToList()
                    .IndexOf(source);

            return new RowIdentity(MySqlGraphStoredRowIdentity.Create(envelope, slot, source, row));
        }
    }
}
