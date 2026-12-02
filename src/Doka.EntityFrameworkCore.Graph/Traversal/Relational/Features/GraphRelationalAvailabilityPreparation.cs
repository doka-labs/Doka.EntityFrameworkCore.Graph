namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Prepares bounded actual owner pages through the shared window and recurrence authorities.</summary>
internal sealed class GraphRelationalAvailabilityPreparation<TNodeKey> : IDisposable
    where TNodeKey : notnull
{
    private readonly GraphModelDescriptor _descriptor;
    private readonly GraphExecutionScope _execution;
    private readonly IGraphFeatureReadSource<TNodeKey> _features;
    private readonly GraphTimePolicy _policy;
    private readonly Dictionary<string, CalendarZoneCapture> _zones = new(StringComparer.Ordinal);
    private bool _disposed;

    internal GraphRelationalAvailabilityPreparation(
        GraphModelDescriptor descriptor,
        IGraphFeatureReadSource<TNodeKey> features,
        GraphExecutionScope execution
    )
    {
        _descriptor = descriptor;
        _policy = _descriptor.TimePolicy ?? GraphTimePolicy.Ticks;
        _features = features;
        _execution = execution;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Exception? failure = null;

        foreach (var capture in _zones.Values)
        {
            failure = capture.Release(failure);
            _execution.Release(1);
        }

        _zones.Clear();
        GraphReadCleanup.Throw(failure);
    }

    internal static IReadOnlyList<GraphRoleDescriptor> Roles(
        GraphSourceDescriptor source
    ) => source
        .Roles
        .Where(role => role.Kind is GraphRoleKind.ValidityStart or GraphRoleKind.ValidityEnd
            || (role.Kind is GraphRoleKind.ValidityPresence && (role.Flags & GraphRoleFlags.Multiple) == 0))
        .ToArray();

    internal async ValueTask<AvailabilityPage> PrepareAsync(
        IGraphFeaturePage<TNodeKey> originals,
        IReadOnlyList<GraphRoleDescriptor> roles,
        CancellationToken cancellationToken
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var result = new AvailabilityPage(_execution, originals.Count);

        try
        {
            var start = GraphRelationalFeatureDecoding.Find(roles, GraphRoleKind.ValidityStart);
            var end = GraphRelationalFeatureDecoding.Find(roles, GraphRoleKind.ValidityEnd);
            var presence = GraphRelationalFeatureDecoding.Find(roles, GraphRoleKind.ValidityPresence);
            var multiple = originals.Source.Roles.Any(role => role.Kind is GraphRoleKind.ValidityPresence
                && (role.Flags & GraphRoleFlags.Multiple) != 0);

            for (var index = 0; index < originals.Count; index++)
            {
                _execution.Checkpoint(cancellationToken);

                if (start >= 0)
                {
                    var values = originals.Rows[index].Values;

                    if (presence < 0
                        || (bool)values[presence]!)
                    {
                        result.AddWindow(
                            index,
                            _policy.NormalizeWindow(
                                GraphRelationalFeatureDecoding.DecodeWindow(values[start], values[end])));
                    }
                }
                else if (!multiple)
                {
                    result.AddWindow(index, new GraphTimeWindow(null, null));
                }
            }

            // WHY: Keep ordered index access to prepare frozen source bindings in their existing order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < _descriptor.Sources.Count; index++)
            {
                var child = _descriptor.Sources[index];

                if (!StringComparer.Ordinal.Equals(child.OwnerPath, originals.Source.Path))
                {
                    continue;
                }

                // WHY: Only these two child families contribute availability; keep their actions directly visible.
                // ReSharper disable once ConvertIfStatementToSwitchStatement
                if (child.Kind is GraphSourceKind.Window)
                {
                    await ReadWindowsAsync(child, originals, result, cancellationToken)
                        .ConfigureAwait(false);
                }
                else if (child.Kind is GraphSourceKind.Recurrence)
                {
                    await ReadRecurrencesAsync(child, originals, result, cancellationToken)
                        .ConfigureAwait(false);
                }
            }

            result.Complete();

            return result;
        }
        catch (Exception primary)
        {
            GraphReadCleanup.Throw(GraphReadCleanup.Capture(result, primary));

            throw;
        }
    }

    private async Task ReadWindowsAsync(
        GraphSourceDescriptor source,
        IGraphFeaturePage<TNodeKey> parents,
        AvailabilityPage result,
        CancellationToken cancellationToken,
        bool skipCleared = false
    )
    {
        var roles = Roles(source);
        var start = GraphRelationalFeatureDecoding.Find(roles, GraphRoleKind.ValidityStart);
        var end = GraphRelationalFeatureDecoding.Find(roles, GraphRoleKind.ValidityEnd);
        using var cursor = _features.OpenOwned(source, parents, roles);

        while (true)
        {
            using var page = await cursor
                .ReadAsync(128, cancellationToken)
                .ConfigureAwait(false);

            if (page is null)
            {
                return;
            }

            for (var index = 0; index < page.Count; index++)
            {
                _execution.Checkpoint(cancellationToken);
                var value = page.Rows[index];

                if (skipCleared
                    && parents
                        .Rows[value.OwnerOrdinal]
                        .Values[1] is true)
                {
                    continue;
                }

                result.AddWindow(
                    value.OwnerOrdinal,
                    _policy.NormalizeWindow(
                        GraphRelationalFeatureDecoding.DecodeWindow(value.Values[start], value.Values[end])));
            }
        }
    }

    private async Task ReadRecurrencesAsync(
        GraphSourceDescriptor source,
        IGraphFeaturePage<TNodeKey> parents,
        AvailabilityPage result,
        CancellationToken cancellationToken
    )
    {
        using var cursor = _features.OpenOwnedRecurrences(source, parents);

        while (true)
        {
            using var rules = await cursor
                .ReadAsync(128, cancellationToken)
                .ConfigureAwait(false);

            if (rules is null)
            {
                return;
            }

            using var exceptions = new AvailabilityPage(_execution, rules.Count);

            // WHY: Keep ordered index access to select recurrence children in their stored source order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < _descriptor.Sources.Count; index++)
            {
                var child = _descriptor.Sources[index];

                if (child.Kind is GraphSourceKind.Window
                    && StringComparer.Ordinal.Equals(child.OwnerPath, source.Path))
                {
                    await ReadWindowsAsync(child, rules, exceptions, cancellationToken, skipCleared: true)
                        .ConfigureAwait(false);
                }
            }

            for (var index = 0; index < rules.Count; index++)
            {
                _execution.Checkpoint(cancellationToken);
                var row = rules.Rows[index];

                if (row.Values[1] is true)
                {
                    continue;
                }

                var rule = row.Values[0] as GraphRecurrence;
                var cuts = exceptions.Windows(index);
                var zone = rule is GraphRecurrence.Calendar calendar
                    ? Zone(calendar.TimeZoneId)
                    : null;

                var prepared = GraphRelationalFeatureDecoding.PrepareRecurrence(rule, cuts, _policy, zone);
                IGraphJourneyAvailabilitySource? exclusions = cuts.Count == 0
                    ? null
                    : new GraphWindowSetAvailabilitySource(cuts);

                var availability = prepared.Periodic is { } periodic
                    ? new GraphRecurrenceAvailabilitySource(periodic, exclusions)
                    : new GraphRecurrenceAvailabilitySource(prepared.Calendar!, exclusions);

                result.AddSource(row.OwnerOrdinal, availability, checked(cuts.Count + 1));
            }
        }
    }

    private CalendarZoneSnapshot Zone(
        string id
    )
    {
        if (_zones.TryGetValue(id, out var known))
        {
            return known.Snapshot;
        }

        _execution.Retain(1);
        CalendarZoneCapture? capture = null;

        try
        {
            capture = CalendarZonePreparation.Capture(id, _execution);
            _zones.Add(id, capture);

            return capture.Snapshot;
        }
        catch (Exception primary)
        {
            var failure = capture?.Release(primary) ?? primary;
            _execution.Release(1);
            GraphReadCleanup.Throw(failure);

            throw;
        }
    }

    /// <summary>Owns all prepared contribution payload until its consumer releases the page facts.</summary>
    internal sealed class AvailabilityPage : IDisposable
    {
        private readonly GraphExecutionScope _execution;
        private readonly IGraphJourneyAvailabilitySource?[] _prepared;
        private readonly List<IGraphJourneyAvailabilitySource>[] _sources;
        private readonly List<GraphTimeWindow>[] _windows;
        private bool _disposed;
        private long _retained;

        internal AvailabilityPage(
            GraphExecutionScope execution,
            int count
        )
        {
            _execution = execution;
            execution.Retain(count);
            _retained = count;
            _windows = new List<GraphTimeWindow>[count];
            _sources = new List<IGraphJourneyAvailabilitySource>[count];
            _prepared = new IGraphJourneyAvailabilitySource?[count];

            for (var index = 0; index < count; index++)
            {
                _windows[index] = [];
                _sources[index] = [];
            }
        }

        private int Count => _prepared.Length;

        internal IGraphJourneyAvailabilitySource this[
            int index
        ] => !_disposed
            ? _prepared[index]!
            : throw new ObjectDisposedException(nameof(AvailabilityPage));

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            Array.Clear(_prepared);
            Array.Clear(_windows);
            Array.Clear(_sources);
            _execution.Release(_retained);
            _retained = 0;
        }

        internal void AddWindow(
            int ordinal,
            GraphTimeWindow window
        )
        {
            Reserve(1);
            _windows[ordinal]
                .Add(window);
        }

        internal GraphWindowSet Windows(
            int ordinal
        )
        {
            var count = _windows[ordinal].Count;
            Reserve(count);
            var windows = GraphWindowSet.Create(CollectionsMarshal.AsSpan(_windows[ordinal]));
            Release(count - windows.Count);

            return windows;
        }

        internal void AddSource(
            int ordinal,
            IGraphJourneyAvailabilitySource source,
            int records
        )
        {
            Reserve(records);
            _sources[ordinal]
                .Add(source);
        }

        internal void Complete()
        {
            for (var index = 0; index < Count; index++)
            {
                var finite = Windows(index);
                Release(_windows[index].Count);
                _windows[index] = [];
                AddSource(index, new GraphWindowSetAvailabilitySource(finite), 1);

                if (_sources[index].Count == 1)
                {
                    _prepared[index] = _sources[index][0];
                }
                else
                {
                    Reserve(_sources[index].Count);
                    _prepared[index] = new GraphUnionAvailabilitySource(_sources[index]);
                }

                _sources[index] = [];
            }
        }

        private void Reserve(
            int count
        )
        {
            _execution.Retain(count);
            _retained = checked(_retained + count);
        }

        private void Release(
            int count
        )
        {
            _execution.Release(count);
            _retained -= count;
        }
    }
}
