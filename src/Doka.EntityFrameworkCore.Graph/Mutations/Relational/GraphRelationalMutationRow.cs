namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Owns detached model-value snapshots and their explicit retained-state reservations.</summary>
internal sealed class GraphRelationalMutationRow : IDisposable
{
    private readonly GraphExecutionScope _execution;

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private readonly Dictionary<IProperty, object?> _values;
    private EdgeKind? _capturedKind;
    private bool _disposed;

    private long _keyReservations;

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private Dictionary<GraphKeyDescriptor, object>? _keys;

    // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core and
    // ADO.NET exchange them as object.
    /// <summary>Captures one complete physical row without retaining a Host entity or change tracker entry.</summary>
    internal GraphRelationalMutationRow(
        GraphSourceDescriptor source,
        IReadOnlyDictionary<IProperty, object?> values,
        GraphExecutionScope execution
    )
    {
        Source = source;
        _execution = execution;
        _values = new Dictionary<IProperty, object?>(values.Count);
        execution.Retain(1);

        try
        {
            foreach (var pair in values)
            {
                execution.Retain(1);

                try
                {
                    _values.Add(pair.Key, GraphRelationalProjection.Snapshot(pair.Key, pair.Value));
                }
                catch
                {
                    execution.Release(1);

                    throw;
                }
            }
        }
        catch
        {
            execution.Release(_values.Count + 1L);
            _values.Clear();

            throw;
        }
    }

    /// <summary>Gets the exact declared source whose physical row was protected.</summary>
    internal GraphSourceDescriptor Source { get; }

    // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core and
    // ADO.NET exchange them as object.
    /// <summary>Gets detached mapped values while this row owns its reservation.</summary>
    internal IReadOnlyDictionary<IProperty, object?> Values
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            return _values;
        }
    }

    /// <summary>Gets whether the actual private proof was retired before a restricted physical owner delete.</summary>
    internal bool PrivateRetired { get; private set; }

    /// <summary>Gets the original native structural kind captured before its owner can change.</summary>
    internal EdgeKind? CapturedKind
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            return _capturedKind;
        }
    }

    /// <summary>Releases client snapshots only; native protection remains with the original Host transaction.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _execution.Release(_values.Count + 1L + _keyReservations);
        _keyReservations = 0;
        _keys?.Clear();
        _values.Clear();
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    /// <summary>Reads a retained mapped component; omission is an invariant failure.</summary>
    internal object? Value(
        IProperty property
    ) => Values.TryGetValue(property, out var value)
        ? value
        : throw new GraphMutationRejectedException(
            GraphMutationRejectionReason.StateInvariantViolation,
            "The protected physical row omitted a required mapped component.");

    /// <summary>Records only the completed shared private-retirement producer on this original row witness.</summary>
    internal void MarkPrivateRetired() => PrivateRetired = true;

    /// <summary>Retains only the actual resolved directed or undirected kind of this frozen row.</summary>
    internal void CaptureKind(
        EdgeKind kind
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (kind is not (EdgeKind.Directed or EdgeKind.Undirected)
            || (_capturedKind is { } captured && captured != kind))
        {
            throw GraphRelationalMutationRows.Invariant(
                "A frozen original cannot change its captured structural kind.");
        }

        _capturedKind = kind;
    }

    // WHY: A mapped column value carries the CLR type of its EF Core property; EF Core and ADO.NET exchange it as
    // object.
    /// <summary>Gets an original canonical-key witness already observed before an owner mutation.</summary>
    internal bool TryGetKey(
        GraphKeyDescriptor key,
        out object? value
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        value = null;

        return _keys?.TryGetValue(key, out value) is true;
    }

    // WHY: A mapped column value carries the CLR type of its EF Core property; EF Core and ADO.NET exchange it as
    // object.
    /// <summary>Captures native canonical coordinates before their original owner can change or disappear.</summary>
    internal object CaptureKey(
        GraphKeyDescriptor key,
        object value
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (TryGetKey(key, out var existing))
        {
            return existing ?? throw GraphRelationalMutationRows.Invariant("A required canonical key is null.");
        }

        var count = key.Components.Count + 1L;
        _execution.Retain(count);

        try
        {
            var snapshot = GraphRelationalProjection.Compose(key, GraphRelationalProjection.Split(key, value));
            (_keys ??= new Dictionary<GraphKeyDescriptor, object>(ReferenceEqualityComparer.Instance)).Add(
                key,
                snapshot);

            _keyReservations += count;

            return snapshot;
        }
        catch
        {
            _execution.Release(count);

            throw;
        }
    }
}
