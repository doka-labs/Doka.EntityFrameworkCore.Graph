namespace Doka.EntityFrameworkCore.Graph;

// WHY: This type exchanges mapped column values, which carry the CLR types of different EF Core properties; EF Core and
// ADO.NET accept them only as object.
/// <summary>Reads one captured ordered index generation without changing graph relationships.</summary>
/// <typeparam name="TGraphKey">The complete graph-instance key.</typeparam>
/// <typeparam name="TNodeKey">The complete node key.</typeparam>
/// <typeparam name="TSortKey">The declared scalar or composite sort key.</typeparam>
/// <remarks>Results contain captured index values and references, not historical Host entities.</remarks>
[PublicAPI]
public sealed partial class GraphOrderedIndexSnapshot<TGraphKey, TNodeKey, TSortKey>
    : IDisposable, IGraphNodeIndexProcessGeneration
    where TGraphKey : notnull
    where TNodeKey : notnull
{
    private readonly GraphNodeIndexBinding<TGraphKey, TNodeKey> _binding;
    private readonly GraphNodeIndexSnapshotLifetime _lifetime;
    private readonly IComparer<NodeReference<TGraphKey, TNodeKey>> _nodeOrder;
    private readonly IDisposable? _pin;
    private bool _disposed;
    private GraphOrderedIndex<TGraphKey, TNodeKey, TSortKey>? _process;
    private GraphNodeIndexStoredGeneration? _stored;

    internal GraphOrderedIndexSnapshot(
        GraphNodeIndexBinding<TGraphKey, TNodeKey> binding,
        Guid generation,
        GraphOrderedIndex<TGraphKey, TNodeKey, TSortKey> process,
        IComparer<NodeReference<TGraphKey, TNodeKey>> nodeOrder,
        GraphNodeIndexSnapshotLifetime? lifetime = null
    )
    {
        ArgumentNullException.ThrowIfNull(nodeOrder);
        _binding = binding;
        _process = process;
        _nodeOrder = nodeOrder;
        _lifetime = lifetime ?? new GraphNodeIndexSnapshotLifetime();
        Generation = generation;
        Count = process.Count;
    }

    internal GraphOrderedIndexSnapshot(
        GraphNodeIndexBinding<TGraphKey, TNodeKey> binding,
        GraphNodeIndexStoredGeneration stored,
        IComparer<NodeReference<TGraphKey, TNodeKey>> nodeOrder,
        GraphNodeIndexSnapshotLifetime? lifetime = null
    )
    {
        ArgumentNullException.ThrowIfNull(nodeOrder);
        _binding = binding;
        _stored = stored;
        _nodeOrder = nodeOrder;
        _lifetime = lifetime ?? new GraphNodeIndexSnapshotLifetime();
        Generation = stored.Generation;
        Count = stored.Count;
        _pin = GraphNodeIndexReaderPins<TGraphKey, TNodeKey>.Retain(binding, stored.Generation);
    }

    /// <summary>Gets the identity of this captured generation.</summary>
    public Guid Generation { get; }

    /// <summary>Gets the captured number of indexed nodes.</summary>
    public long Count { get; }

    private GraphKeyDescriptor SortKey => _binding.Descriptor.Sources[0].SortKey
        ?? throw new GraphMappingException("The ordered index has no captured sort-key mapping.");

    /// <summary>Releases this view's captured process tree and refuses subsequent reads.</summary>
    /// <remarks>Disposal does not own the Host context or retire persistent database generations.</remarks>
    public void Dispose()
    {
        _disposed = true;
        _process = null;
        _stored = null;
        _pin?.Dispose();
    }

    void IGraphNodeIndexProcessGeneration.Invalidate() => Invalidate();

    /// <summary>Retains captured data while applying the current call budgets to subsequent terminals.</summary>
    internal GraphOrderedIndexSnapshot<TGraphKey, TNodeKey, TSortKey> Rebind(
        GraphNodeIndexBinding<TGraphKey, TNodeKey> binding
    )
    {
        Validate();

        return _process is { } process
            ? new GraphOrderedIndexSnapshot<TGraphKey, TNodeKey, TSortKey>(
                binding,
                Generation,
                process,
                _nodeOrder,
                _lifetime)
            : new GraphOrderedIndexSnapshot<TGraphKey, TNodeKey, TSortKey>(
                binding,
                _stored ?? throw new InvalidOperationException("The captured index has no generation."),
                _nodeOrder,
                _lifetime);
    }

    internal void Invalidate() => _lifetime.Invalidate();

    /// <summary>Describes all entries in the configured total order or its exact reverse.</summary>
    /// <param name="reverse">Whether to reverse the complete key and node tie order.</param>
    /// <returns>A deferred streaming query.</returns>
    public GraphNodeIndexQuery<GraphOrderedEntry<TGraphKey, TNodeKey, TSortKey>> Enumerate(
        bool reverse
    ) => Query(
        new Selection(reverse),
        (process, execution, cancellationToken) => process.Enumerate(reverse, execution, cancellationToken));

    /// <summary>Describes every node whose key compares equal, retaining duplicate sort keys.</summary>
    /// <param name="sortKey">The declared key to find.</param>
    /// <returns>A deferred query in complete node tie order.</returns>
    public GraphNodeIndexQuery<GraphOrderedEntry<TGraphKey, TNodeKey, TSortKey>> Find(
        TSortKey sortKey
    )
    {
        var captured = Capture(sortKey);

        return Query(
            new Selection(false, captured, true, captured, true),
            (process, execution, cancellationToken) => process.Find(Compose(captured), execution, cancellationToken));
    }

    /// <summary>Describes a range in configured order with independently selected endpoint equality.</summary>
    /// <param name="lowerKey">The lower key in configured order.</param>
    /// <param name="lowerInclusive">Whether equal lower keys participate.</param>
    /// <param name="upperKey">The upper key in configured order.</param>
    /// <param name="upperInclusive">Whether equal upper keys participate.</param>
    /// <param name="reverse">Whether to reverse the complete result order.</param>
    /// <returns>A deferred range query retaining duplicate keys; inverted bounds produce an empty result.</returns>
    public GraphNodeIndexQuery<GraphOrderedEntry<TGraphKey, TNodeKey, TSortKey>> Range(
        TSortKey lowerKey,
        bool lowerInclusive,
        TSortKey upperKey,
        bool upperInclusive,
        bool reverse
    )
    {
        var lower = Capture(lowerKey);
        var upper = Capture(upperKey);

        return Query(
            new Selection(reverse, lower, lowerInclusive, upper, upperInclusive),
            (process, execution, cancellationToken) => ProcessRange(
                process,
                lower,
                lowerInclusive,
                upper,
                upperInclusive,
                reverse,
                execution,
                cancellationToken));
    }

    // WHY: A process-local index completes synchronously. Measured in Release on .NET 10.0.15,
    // ValueTask allocates 112 bytes less per completed call than Task.
    /// <summary>Finds the first entry in the configured total order.</summary>
    /// <param name="cancellationToken">Cancels navigation and database work.</param>
    /// <returns>The minimum entry, or null for an empty generation.</returns>
    public ValueTask<GraphOrderedEntry<TGraphKey, TNodeKey, TSortKey>?> MinimumAsync(
        CancellationToken cancellationToken
    ) => FirstAsync(new Selection(false), Navigation.Minimum, default, cancellationToken);

    // WHY: A process-local index completes synchronously. Measured in Release on .NET 10.0.15,
    // ValueTask allocates 112 bytes less per completed call than Task.
    /// <summary>Finds the last entry in the configured total order.</summary>
    /// <param name="cancellationToken">Cancels navigation and database work.</param>
    /// <returns>The maximum entry, or null for an empty generation.</returns>
    public ValueTask<GraphOrderedEntry<TGraphKey, TNodeKey, TSortKey>?> MaximumAsync(
        CancellationToken cancellationToken
    ) => FirstAsync(new Selection(true), Navigation.Maximum, default, cancellationToken);

    // WHY: A process-local index completes synchronously. Measured in Release on .NET 10.0.15,
    // ValueTask allocates 112 bytes less per completed call than Task.
    /// <summary>Finds the preceding node, including duplicate keys resolved by the captured node order.</summary>
    /// <param name="reference">The required indexed node in this complete graph.</param>
    /// <param name="cancellationToken">Cancels navigation and database work.</param>
    /// <returns>The predecessor, or null when the node is first.</returns>
    /// <exception cref="KeyNotFoundException">The required node is not indexed.</exception>
    public ValueTask<GraphOrderedEntry<TGraphKey, TNodeKey, TSortKey>?> PredecessorAsync(
        NodeReference<TGraphKey, TNodeKey> reference,
        CancellationToken cancellationToken
    ) => FirstAsync(new Selection(true), Navigation.Predecessor, reference, cancellationToken);

    // WHY: A process-local index completes synchronously. Measured in Release on .NET 10.0.15,
    // ValueTask allocates 112 bytes less per completed call than Task.
    /// <summary>Finds the following node, including duplicate keys resolved by the captured node order.</summary>
    /// <param name="reference">The required indexed node in this complete graph.</param>
    /// <param name="cancellationToken">Cancels navigation and database work.</param>
    /// <returns>The successor, or null when the node is last.</returns>
    /// <exception cref="KeyNotFoundException">The required node is not indexed.</exception>
    public ValueTask<GraphOrderedEntry<TGraphKey, TNodeKey, TSortKey>?> SuccessorAsync(
        NodeReference<TGraphKey, TNodeKey> reference,
        CancellationToken cancellationToken
    ) => FirstAsync(new Selection(false), Navigation.Successor, reference, cancellationToken);

    // WHY: A process-local index completes synchronously. Measured in Release on .NET 10.0.15,
    // ValueTask allocates 112 bytes less per completed call than Task.
    /// <summary>Finds the first entry whose key is at or after the supplied key in configured order.</summary>
    /// <param name="sortKey">The declared boundary key.</param>
    /// <param name="cancellationToken">Cancels navigation and database work.</param>
    /// <returns>The lower-bound entry, or null when no entry qualifies.</returns>
    public ValueTask<GraphOrderedEntry<TGraphKey, TNodeKey, TSortKey>?> LowerBoundAsync(
        TSortKey sortKey,
        CancellationToken cancellationToken
    ) => FirstAsync(
        new Selection(false, Capture(sortKey), true),
        Navigation.LowerBound,
        default,
        cancellationToken);

    // WHY: A process-local index completes synchronously. Measured in Release on .NET 10.0.15,
    // ValueTask allocates 112 bytes less per completed call than Task.
    /// <summary>Finds the first entry whose key is strictly after the supplied key in configured order.</summary>
    /// <param name="sortKey">The declared boundary key.</param>
    /// <param name="cancellationToken">Cancels navigation and database work.</param>
    /// <returns>The upper-bound entry, or null when no entry qualifies.</returns>
    public ValueTask<GraphOrderedEntry<TGraphKey, TNodeKey, TSortKey>?> UpperBoundAsync(
        TSortKey sortKey,
        CancellationToken cancellationToken
    ) => FirstAsync(
        new Selection(false, Capture(sortKey)),
        Navigation.UpperBound,
        default,
        cancellationToken);

    private GraphNodeIndexQuery<GraphOrderedEntry<TGraphKey, TNodeKey, TSortKey>> Query(
        Selection selection,
        Func<GraphOrderedIndex<TGraphKey, TNodeKey, TSortKey>, GraphExecutionScope, CancellationToken,
            IEnumerable<GraphOrderedEntry<TGraphKey, TNodeKey, TSortKey>>> processRead
    )
    {
        Validate();
        var positionBinding = PositionBinding(selection);
        var projection = new GraphNodeIndexProjectionBinding<GraphOrderedEntry<TGraphKey, TNodeKey, TSortKey>>(
            _binding.Host,
            _binding.GraphInstance,
            _binding.Descriptor,
            _binding.Platform,
            static (value, key) => GraphRelationalProjection.Split(key, value.Reference.Key),
            (session, execution, cancellationToken) => _process is { } process
                ? new GraphNodeIndexStreams<GraphOrderedEntry<TGraphKey, TNodeKey, TSortKey>>(
                    processRead(process, execution, cancellationToken))
                : ReadInSessionAsync(selection, session, execution, cancellationToken));

        return new GraphNodeIndexQuery<GraphOrderedEntry<TGraphKey, TNodeKey, TSortKey>>(
            positionBinding,
            _binding.Execution.Options,
            Validate,
            (execution, cancellationToken) => _process is { } process
                ? new GraphNodeIndexStreams<GraphOrderedEntry<TGraphKey, TNodeKey, TSortKey>>(
                    processRead(process, execution, cancellationToken))
                : ReadNativeAsync(selection, execution, cancellationToken),
            projection,
            Window(selection, positionBinding));
    }

    private object?[] Capture(
        TSortKey sortKey
    )
    {
        Validate();
        var descriptor = SortKey;
        var values = sortKey is null
            ? new object?[descriptor.Components.Count]
            : GraphRelationalProjection.Split(descriptor, sortKey);

        // WHY: Index request values must not retain mutable user-owned buffers while execution is deferred.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var component = 0; component < values.Length; component++)
        {
            var mapped = descriptor.Components[component];
            values[component] = mapped.Property is { } property
                ? GraphRelationalProjection.Snapshot(property.Metadata, values[component])
                : mapped.NativeMapping?.Comparer.Snapshot(values[component]);
        }

        GraphNodeIndexKeyOrder.NormalizeInput(
            descriptor,
            values,
            _binding.Execution.Descriptor.ProviderName
            ?? throw new GraphMappingException("The ordered index has no qualified native provider."));

        return values;
    }

    private TSortKey Compose(
        object?[] values
    )
    {
        if (SortKey.Compose is null
            && values[0] is null)
        {
            // WHY: A nullable scalar sort key is legal; the shared required-identity composer deliberately rejects it.
            return default!;
        }

        return GraphRelationalProjection.Compose<TSortKey>(SortKey, values);
    }

    private void Validate()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _lifetime.Validate();
        _binding.Validate();
    }

    private IEnumerable<GraphOrderedEntry<TGraphKey, TNodeKey, TSortKey>> ProcessRange(
        GraphOrderedIndex<TGraphKey, TNodeKey, TSortKey> process,
        object?[] lower,
        bool lowerInclusive,
        object?[] upper,
        bool upperInclusive,
        bool reverse,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        var lowerKey = Compose(lower);
        var upperKey = Compose(upper);

        // WHY: Facade ranges are set intersections, including inverted endpoints, just like native SQL predicates.
        return process.CompareKeys(lowerKey, upperKey, execution, cancellationToken) > 0
            ? Array.Empty<GraphOrderedEntry<TGraphKey, TNodeKey, TSortKey>>()
            : process.Range(
                lowerKey,
                lowerInclusive,
                upperKey,
                upperInclusive,
                reverse,
                execution,
                cancellationToken);
    }

    private enum Navigation { Minimum, Maximum, Predecessor, Successor, LowerBound, UpperBound }

    private sealed class Selection
    {
        // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them
        // as object.
        internal Selection(
            bool reverse,
            object?[]? lower = null,
            bool lowerInclusive = false,
            object?[]? upper = null,
            bool upperInclusive = false,
            long? anchorOrdinal = null
        )
        {
            Reverse = reverse;
            Lower = lower;
            LowerInclusive = lowerInclusive;
            Upper = upper;
            UpperInclusive = upperInclusive;
            AnchorOrdinal = anchorOrdinal;
        }

        internal bool Reverse { get; }
        internal object?[]? Lower { get; }
        internal bool LowerInclusive { get; }
        internal object?[]? Upper { get; }
        internal bool UpperInclusive { get; }
        internal long? AnchorOrdinal { get; }
    }
}
