using System.Collections;

namespace Doka.Graph;

/// <summary>Owns full-key label publication and compensation without interpreting payload or priority.</summary>
/// <remarks>Map mutations share the arena's single-consumer lifetime and use stable qualified key equality.</remarks>
internal sealed class GraphLabelReferenceMap<TKey, TPayload> : IReadOnlyDictionary<TKey, int>, IDisposable
    where TKey : notnull
    where TPayload : struct
{
    private readonly GraphSearchLabelArena<TPayload> _arena;
    private readonly Dictionary<TKey, int> _entries;
    private bool _disposed;

    /// <summary>Uses the actual arena's scope and the source-qualified complete-key comparer.</summary>
    internal GraphLabelReferenceMap(
        GraphSearchLabelArena<TPayload> arena,
        IEqualityComparer<TKey> comparer
    )
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(comparer);
        _arena = arena;
        _entries = new Dictionary<TKey, int>(comparer);
    }

    /// <summary>Gets the equality authority reused when a consumer starts a separate output map.</summary>
    internal IEqualityComparer<TKey> Comparer => _entries.Comparer;

    /// <summary>Gets whether alias retirement or map-record cleanup independently failed.</summary>
    internal bool CleanupFailed { get; private set; }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        var failure = CaptureClear(null);
        _arena.Execution.Observations?.ChangeCapacity(
            GraphObservationStorage.StateKeyEntries,
            _entries.EnsureCapacity(0),
            0);

        GraphReadCleanup.Throw(failure);
    }

    /// <inheritdoc />
    public int Count
    {
        get
        {
            EnsureLive();

            return _entries.Count;
        }
    }

    /// <inheritdoc />
    public IEnumerable<TKey> Keys
    {
        get
        {
            EnsureLive();

            return _entries.Keys;
        }
    }

    /// <inheritdoc />
    public IEnumerable<int> Values
    {
        get
        {
            EnsureLive();

            return _entries.Values;
        }
    }

    /// <inheritdoc />
    public int this[
        TKey key
    ]
    {
        get
        {
            EnsureLive();

            return _entries[key];
        }
    }

    /// <inheritdoc />
    public bool ContainsKey(
        TKey key
    )
    {
        EnsureLive();

        return _entries.ContainsKey(key);
    }

    /// <inheritdoc />
    public bool TryGetValue(
        TKey key,
        out int value
    )
    {
        EnsureLive();

        return _entries.TryGetValue(key, out value);
    }

    IEnumerator<KeyValuePair<TKey, int>> IEnumerable<KeyValuePair<TKey, int>>.GetEnumerator() => GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>Publishes one map alias, preserving the old owner until successful replacement.</summary>
    internal void Put(
        TKey key,
        int index
    )
    {
        EnsureLive();

        if (_entries.TryGetValue(key, out var old))
        {
            _arena.AddReference(index);

            try
            {
                _entries[key] = index;
            }
            catch (Exception primary)
            {
                _arena.Execution.Observations?.RecordWork(GraphObservationMetric.Compensations);

                // WHY: A throwing qualified comparer must not transfer an unpublished alias into the map.
                GraphReadCleanup.Throw(CaptureRelease(index, primary));

                throw;
            }

            _arena.Execution.Observations?.RecordWork(GraphObservationMetric.MapReplacements);
            GraphReadCleanup.Throw(CaptureRelease(old, null));

            return;
        }

        _arena.Execution.Retain(1, GraphRetainedRole.StateKeyEntry);

        var observations = _arena.Execution.Observations;
        var oldCapacity = observations is null
            ? 0
            : _entries.EnsureCapacity(0);

        var referenced = false;

        try
        {
            _arena.AddReference(index);
            referenced = true;
            _entries.Add(key, index);
            observations?.RecordWork(GraphObservationMetric.MapInserts);
        }
        catch (Exception primary)
        {
            observations?.RecordWork(GraphObservationMetric.Compensations);
            var failure = GraphReadCleanup.Release(_arena.Execution, 1, primary, GraphRetainedRole.StateKeyEntry);
            CleanupFailed |= !ReferenceEquals(primary, failure);

            if (referenced)
            {
                failure = CaptureRelease(index, failure);
            }

            GraphReadCleanup.Throw(failure);

            throw;
        }
        finally
        {
            // WHY: EnsureCapacity(0) observes existing storage and cannot grow it just for measurement.
            observations?.ChangeCapacity(
                GraphObservationStorage.StateKeyEntries,
                oldCapacity,
                _entries.EnsureCapacity(0));
        }
    }

    /// <summary>Retires all aliases before clearing keys and releasing their separately counted map entries.</summary>
    internal Exception? CaptureClear(
        Exception? primary
    )
    {
        var count = _entries.Count;

        // WHY: Carry cleanup failures through every alias release before clearing the dictionary owner.
        // ReSharper disable once ForeachCanBeConvertedToQueryUsingAnotherGetEnumerator
        foreach (var index in _entries.Values)
        {
            primary = CaptureRelease(index, primary);
        }

        _entries.Clear();
        _arena.Execution.Observations?.RecordWork(GraphObservationMetric.MapClearedEntries, count);

        var failure = GraphReadCleanup.Release(_arena.Execution, count, primary, GraphRetainedRole.StateKeyEntry);
        CleanupFailed |= !ReferenceEquals(primary, failure);

        return failure;
    }

    /// <summary>Retires only the currently matched key/index while independent label aliases remain valid.</summary>
    /// <remarks>The expected index requires a live owner; it is not an ABA-safe token after slot reuse.</remarks>
    internal Exception? CaptureRemove(
        TKey key,
        int expectedIndex,
        Exception? primary
    )
    {
        EnsureLive();

        try
        {
            if (!_entries.TryGetValue(key, out var current)
                || current != expectedIndex
                || !_entries.Remove(key))
            {
                return primary;
            }
        }
        catch (Exception failure)
        {
            // WHY: Dictionary comparer calls precede removal, so neither ownership nor accounting transferred.
            return GraphReadCleanup.Combine(primary, failure);
        }

        _arena.Execution.Observations?.RecordWork(GraphObservationMetric.MapRemovals);
        primary = CaptureRelease(expectedIndex, primary);

        var cleanup = GraphReadCleanup.Release(_arena.Execution, 1, primary, GraphRetainedRole.StateKeyEntry);
        CleanupFailed |= !ReferenceEquals(primary, cleanup);

        return cleanup;
    }

    /// <summary>Enumerates a borrowed completed map synchronously without creating another dictionary copy.</summary>
    public Dictionary<TKey, int>.Enumerator GetEnumerator()
    {
        EnsureLive();

        return _entries.GetEnumerator();
    }

    /// <summary>Gets existing active map storage without allocating a diagnostic dictionary.</summary>
    internal MapObservation Observe() => _arena.Execution.Observations is null || _disposed
        ? default
        : new MapObservation(_entries.Count, _entries.EnsureCapacity(0));

    /// <summary>Classifies an existing payload index by a synchronous scan without invoking the key comparer.</summary>
    internal bool ContainsObservedIndex(
        int index
    )
    {
        var observations = _arena.Execution.Observations;

        if (observations is null || _disposed)
        {
            return false;
        }

        long scanned = 0;
        var found = false;

        foreach (var entry in _entries)
        {
            scanned++;

            if (entry.Value == index)
            {
                found = true;

                break;
            }
        }

        observations.RecordWork(GraphObservationMetric.ObservationMapEntriesScanned, scanned);

        return found;
    }

    private Exception? CaptureRelease(
        int index,
        Exception? primary
    )
    {
        var failure = _arena.CaptureRelease(index, primary);
        CleanupFailed |= !ReferenceEquals(primary, failure);

        return failure;
    }

    private void EnsureLive() => ObjectDisposedException.ThrowIf(_disposed, this);

    /// <summary>Reports current entries and active-owner capacity, not unique managed bytes.</summary>
    internal readonly record struct MapObservation(
        int Entries,
        int Capacity
    );
}
