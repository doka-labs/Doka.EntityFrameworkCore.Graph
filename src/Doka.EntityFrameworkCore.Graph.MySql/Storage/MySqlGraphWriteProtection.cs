namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: This type exchanges mapped column values, which carry the CLR types of different EF Core properties; EF Core and
// ADO.NET accept them only as object.
/// <summary>
/// Owns current scalar witnesses and native protection acquired inside one existing mutation frame.
/// </summary>
/// <remarks>
/// Factories perform real IO. Disposing this handle releases client witnesses, never Host locks or its
/// transaction. Independent participation dependencies require their separately qualified Host proof.
/// </remarks>
internal sealed partial class MySqlGraphWriteProtection : IDisposable
{
    private readonly AcquisitionKind _acquisitionKind;
    private readonly GraphBinding _binding;

    private readonly MySqlGraphMutationBoundary _boundary;

    // WHY: The operation is an identity token of the owning unit, which differs per mutation kind; it is only
    // compared by reference to reject a handle attached to another operation.
    private readonly object _operation;
    private readonly List<ProtectedRow> _originals = [];
    private readonly List<ProtectedRow> _rows = [];

    private readonly object?[] _scope;

    // WHY: The field keyword would drop readonly; a get-only class property gets a mutable backing field.
    // ReSharper disable once ReplaceWithFieldKeyword
    private readonly GraphRelationalAdjacencyShape? _shape;
    private readonly MySqlGraphNativeProofGuard? _sourceGuard;
    private readonly Dictionary<GraphAdjacencyTableRole, MySqlGraphMutationTable> _tables = [];
    private GraphSourceKey? _additionKey;
    private ProtectedRow? _addressFrom;
    private EdgeKind? _addressKind;
    private ProtectedRow? _addressTo;
    private GraphArcSet _arcs;
    private List<CanonicalPrincipalRead>? _canonicalPrincipals;
    private bool _disposed;
    private MySqlGraphFeatureProtection.Protection? _features;

    private GenerationProtection? _generationState;
    private long _hostAddressReservations;
    private Dictionary<object?[], OriginalAddress>? _hostOriginalAddresses;
    private HostRangeRead? _hostRange;
    private bool _invalidated;
    private long _maintenanceEffectVersion;
    private Dictionary<GraphSourceDescriptor, OriginalAddress>? _originalAddresses;
    private ProofStorageCatalog? _proofStorageCatalog;
    private SourceWitnessCatalog? _sourceWitnesses;
    private ProtectedRow? _verifiedInsertion;

    private MySqlGraphWriteProtection(
        MySqlGraphMutationScope frame,
        GraphBinding binding,
        GraphInstanceKey graphKey,
        object operation,
        AcquisitionKind acquisitionKind = AcquisitionKind.Local,
        MySqlGraphNativeProofGuard? sourceGuard = null,
        MySqlGraphPrivateProofInitializationScope? initialization = null
    )
    {
        Frame = frame;
        _binding = binding;
        _sourceGuard = sourceGuard;
        Initialization = initialization;
        GraphKey = graphKey;
        _operation = operation;
        _acquisitionKind = acquisitionKind;
        _boundary = frame.Boundary;
        var scopeKey = binding
            .Descriptor
            .Sources
            .Select(source => source.GraphKey)
            .FirstOrDefault(key => key is not null);

        _scope = scopeKey is null
            ? [(byte)1]
            : graphKey.Split(scopeKey);

        if (binding.Descriptor.Adjacency is { } adjacency)
        {
            var shape = binding.Descriptor.StorageShape
                ?? throw Invariant("The configured adjacency has no complete storage shape.");

            // WHY: The immutable compiler document is encoded once per weakly owned model shape,
            // rather than allocating its complete UTF8 representation for every local edge mutation.
            var encoded = GraphRelationalAdjacencyShape.For(shape);
            _shape = encoded;

            // WHY: Bind only the actual immutable model roles. Table names and copied column mappings
            // are not reconstructed from access-type names, requested compact flags or public keys.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < adjacency.Tables.Count; index++)
            {
                var role = adjacency.Tables[index];
                var metadata = binding.Context.Model.FindEntityType(role.EntityName)
                    ?? throw Invariant("A configured adjacency role is absent from the actual model.");

                _tables.Add(
                    role.Role,
                    new MySqlGraphMutationTable(
                        metadata,
                        binding.Context.GetService<ISqlGenerationHelper>()));
            }

            // WHY: Every derived layout consumes post-DML originals, including layouts that retain
            // their native witness. Reuse the exact guarded address rather than accepting an arbitrary
            // same-frame source row; the no-adjacency route retains no additional address state.
            _originalAddresses = [];
        }
    }

    /// <summary>Gets the existing frame; all dependent work borrows this same lease and execution.</summary>
    internal MySqlGraphMutationScope Frame { get; }

    /// <summary>Gets the actual graph model used to bind every protected witness and storage role.</summary>
    internal GraphModelDescriptor Descriptor => _binding.Descriptor;

    /// <summary>Gets the complete graph-instance operand, without replacing its native comparison.</summary>
    internal GraphInstanceKey GraphKey { get; }

    /// <summary>Gets this actual typed operation's immutable Host binding for protected source construction.</summary>
    internal GraphBinding Binding
    {
        get
        {
            ValidateSourceOperand(Frame);

            return _binding;
        }
    }

    /// <summary>Gets one protected full scalar row for each distinct existing logical original.</summary>
    internal IReadOnlyList<ProtectedRow> Originals => _originals;

    /// <summary>Gets protected claimed endpoints, when this operation requires them.</summary>
    internal ProtectedRow? From { get; private set; }

    /// <summary>Gets the protected target without imposing CLR ordering on its identity.</summary>
    internal ProtectedRow? To { get; private set; }

    /// <summary>Gets the protected source of the addressed simple identity, separately from a creation claim.</summary>
    private ProtectedRow? AddressFrom => _addressFrom ?? From;

    /// <summary>Gets the protected target of the addressed identity without reversing the original.</summary>
    private ProtectedRow? AddressTo => _addressTo ?? To;

    /// <summary>Gets the shared arc policy derived from complete native endpoint equality.</summary>
    internal GraphArcSet Arcs => _arcs;

    /// <summary>Gets the native generation/header authority inside this operation's existing boundary.</summary>
    internal GenerationProtection GenerationState
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (_invalidated)
            {
                throw new InvalidOperationException("The native write protection is no longer valid for this frame.");
            }

            // WHY: Read-only generation access stays local; native entry operations validate the frame.
            return _generationState ??= new GenerationProtection(this);
        }
    }

    /// <summary>Gets the actual stored scope representatives captured from this Host transition's header.</summary>
    internal IReadOnlyList<object?> HostScopeValues
    {
        get
        {
            Validate();

            if (_acquisitionKind is not AcquisitionKind.Host)
            {
                throw Invariant("Stored Host scope representatives require an actual Host transition.");
            }

            return _scope;
        }
    }

    private SourceWitnessCatalog SourceWitnesses => _sourceWitnesses ??= new SourceWitnessCatalog(this);

    private ProofStorageCatalog ProofStorages => _proofStorageCatalog ??= new ProofStorageCatalog(this);

    private GraphRelationalAdjacencyShape Shape => _shape
        ?? throw Invariant("This operation requires its configured complete adjacency shape.");

    /// <summary>Releases only client-owned scalar rows and generation reservations.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        var failure = GraphReadCleanup.Capture(_features, null);
        _features = null;

        if (_proofStorageCatalog is { } proofStorages)
        {
            failure = proofStorages.Release(failure);
            _proofStorageCatalog = null;
        }

        // WHY: Each retained witness has one owner even when From and To name the same native row.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < _rows.Count; index++)
        {
            var cleanup = GraphReadCleanup.Capture(_rows[index], null);

            if (cleanup is not null)
            {
                failure = MySqlGraphMutationCleanup.Append(Frame.Boundary, failure, cleanup);
            }
        }

        if (_generationState is { } generations)
        {
            failure = generations.Release(failure);
            _generationState = null;
        }

        _originals.Clear();
        _originalAddresses?.Clear();
        _hostOriginalAddresses?.Clear();
        if (_lifecycle is { } lifecycle)
        {
            failure = lifecycle.Release(failure);
            _lifecycle = null;
        }

        failure = MySqlGraphMutationCleanup.Release(
            Frame.Boundary,
            Frame.Execution,
            _hostAddressReservations,
            failure);

        _hostAddressReservations = 0;
        if (_canonicalPrincipals is { } principals)
        {
            failure = MySqlGraphMutationCleanup.Release(Frame.Boundary, Frame.Execution, principals.Count, failure);
            principals.Clear();
        }

        if (_sourceWitnesses is { } sourceWitnesses)
        {
            failure = sourceWitnesses.Release(failure);
            _sourceWitnesses = null;
        }

        _rows.Clear();
        From = null;
        To = null;
        _verifiedInsertion = null;
        _addressFrom = null;
        _addressTo = null;
        _additionKey = null;
        Array.Clear(_scope);
        GraphReadCleanup.Throw(failure);
    }

    /// <summary>Checks the original frame before dependent reads, compact resolution or derived effects.</summary>
    internal void Validate() => ValidateSourceOperand(Frame);

    /// <summary>Gets an actually selected immutable table binding from this protected graph layout.</summary>
    internal MySqlGraphMutationTable Table(
        GraphAdjacencyTableRole role
    )
    {
        Validate();

        return _tables.TryGetValue(role, out var table)
            ? table
            : throw Unsupported("The actual graph layout does not select this compact storage role.");
    }

    private Dictionary<IProperty, object?> ScopeValues(
        GraphSourceDescriptor source
    )
    {
        var values = new Dictionary<IProperty, object?>();

        if (source.GraphKey is { } key)
        {
            var parts = GraphKey.Split(key);

            for (var index = 0; index < key.Components.Count; index++)
            {
                var component = key.Components[index];

                if (component.Property is { } property)
                {
                    values.Add(property.Metadata, parts[index]);
                }
            }
        }

        return values;
    }

    internal Dictionary<IProperty, object?> ScopeValues(
        MySqlGraphMutationTable table
    )
    {
        var header = _tables[GraphAdjacencyTableRole.Scope];
        var properties = header.Metadata.FindPrimaryKey()!.Properties;
        var values = new Dictionary<IProperty, object?>(properties.Count);

        if (properties.Count != _scope.Length)
        {
            throw Invariant("The installed scope tuple differs from the complete canonical graph scope.");
        }

        for (var index = 0; index < properties.Count; index++)
        {
            values.Add(table.Property(properties[index].Name), _scope[index]);
        }

        return values;
    }

    private static string Assign(
        MySqlGraphMutationTable table,
        IReadOnlyDictionary<IProperty, object?> values,
        List<MySqlGraphParameter> parameters
    ) => table.Assign(values, parameters);

    private static string Match(
        MySqlGraphMutationTable table,
        IReadOnlyDictionary<IProperty, object?> values,
        List<MySqlGraphParameter> parameters,
        string? alias = null
    ) => table.Match(values, parameters, alias);

    private static string TableAddress(
        MySqlGraphMutationTable table
    ) => table.Address;

    private string Quote(
        string value
    ) => _binding
        .Context
        .GetService<ISqlGenerationHelper>()
        .DelimitIdentifier(value);

    private static string Column(
        MySqlGraphMutationTable table,
        IProperty property
    ) => table.Column(property);

    private static GraphMutationRejectedException Invariant(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);

    private static GraphQueryException Unsupported(
        string message
    ) => new(GraphQueryFailureReason.UnsupportedCombination, message);

    private enum SourceCapturePhase { BeforeSource, CurrentReadback }

    private enum AcquisitionKind { Local, Host, Bootstrap, Inspection, Rebuild, Online }
}
