namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphRelationalMutationState
{
    private static readonly ConditionalWeakTable<GraphRelationalMutationStore, HostLifecycle> s_lifecycles = new();

    /// <summary>Records only actual coordinated Host transitions during one explicit lifecycle callback.</summary>
    internal static HostLifecycle BeginHostLifecycle(
        GraphRelationalMutationStore store
    )
    {
        var owner = new HostLifecycle(store);

        try
        {
            s_lifecycles.Add(store, owner);

            return owner;
        }
        catch
        {
            owner.Dispose();

            throw;
        }
    }

    internal static bool ReusePrivateRetirement(
        GraphRelationalMutationStore store,
        GraphRelationalMutationRow owner
    )
    {
        if (!s_lifecycles.TryGetValue(store, out var lifecycle)
            || !lifecycle.HasRetirement(owner))
        {
            return false;
        }

        owner.MarkPrivateRetired();

        return true;
    }

    internal static void RecordPrivateRetirement(
        GraphRelationalMutationStore store,
        GraphRelationalMutationRow owner
    )
    {
        if (s_lifecycles.TryGetValue(store, out var lifecycle))
        {
            lifecycle.RecordRetirement(owner);
        }
    }

    // WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls):
    // a synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
    // allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
    /// <summary>Preserves genuine completed Host maintenance until the enclosing lifecycle consumes it.</summary>
    internal sealed class HostLifecycle : IDisposable
    {
        private readonly GraphExecutionScope _execution;
        private readonly List<GraphRelationalMutationRow> _retirements = [];
        private readonly GraphRelationalMutationStore _store;
        private readonly List<Transition> _transitions = [];
        private bool _completed;
        private bool _disposed;

        internal HostLifecycle(
            GraphRelationalMutationStore store
        )
        {
            _store = store;
            _execution = store.Execution;
            _execution.Retain(1);
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;

            if (s_lifecycles.TryGetValue(_store, out var current)
                && ReferenceEquals(current, this))
            {
                s_lifecycles.Remove(_store);
            }

            for (var index = _transitions.Count - 1; index >= 0; index--)
            {
                _transitions[index]
                    .Before
                    ?.Dispose();

                _transitions[index]
                    .After
                    ?.Dispose();
            }

            for (var index = _retirements.Count - 1; index >= 0; index--)
            {
                _retirements[index]
                    .Dispose();
            }

            _execution.Release(_transitions.Count + _retirements.Count + 1L);
            _transitions.Clear();
            _retirements.Clear();
        }

        /// <summary>Seals the actual returned Host callback; this does not fabricate a changed row.</summary>
        internal void Complete() => _completed = true;

        internal async ValueTask<bool> ContainsAsync(
            GraphRelationalMutationRow? before,
            GraphRelationalMutationRow? after,
            CancellationToken cancellationToken
        )
        {
            if (!_completed
                || _disposed
                || (before is null && after is null))
            {
                return false;
            }

            var point = after ?? before!;
            var found = false;
            GraphRelationalMutationRow? first = null;
            GraphRelationalMutationRow? last = null;

            // WHY: Keep ordered index access to resolve retained transitions in their recorded order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < _transitions.Count; index++)
            {
                var candidate = _transitions[index];
                var original = candidate.After ?? candidate.Before!;

                if (!SameStoredPoint(point, original))
                {
                    continue;
                }

                if (!found)
                {
                    first = candidate.Before;
                    found = true;
                }

                last = candidate.After;
            }

            return found
                && before is null == first is null
                && after is null == last is null
                && (after is not null && last is not null
                    ? await _store
                        .MatchAsync(after, last.Values, cancellationToken)
                        .ConfigureAwait(false)
                    : before is not null && first is not null && SameStoredPoint(before, first));
        }

        internal void Record(
            GraphRelationalMutationRow? before,
            GraphRelationalMutationRow? after
        )
        {
            if (_completed || _disposed)
            {
                return;
            }

            GraphRelationalMutationRow? old = null;
            GraphRelationalMutationRow? current = null;
            var retained = false;

            try
            {
                old = before is null
                    ? null
                    : new GraphRelationalMutationRow(before.Source, before.Values, _execution);

                current = after is null
                    ? null
                    : new GraphRelationalMutationRow(after.Source, after.Values, _execution);

                _execution.Retain(1);
                retained = true;
                _transitions.Add(new Transition(old, current));
            }
            catch
            {
                old?.Dispose();
                current?.Dispose();

                if (retained)
                {
                    _execution.Release(1);
                }

                throw;
            }
        }

        internal bool HasRetirement(
            GraphRelationalMutationRow owner
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            // WHY: Keep ordered index access to stop at the first retirement matching this stored owner.
            // ReSharper disable once ForCanBeConvertedToForeach
            // ReSharper disable once LoopCanBeConvertedToQuery
            for (var index = 0; index < _retirements.Count; index++)
            {
                if (SameStoredPoint(owner, _retirements[index]))
                {
                    return true;
                }
            }

            return false;
        }

        internal void RecordRetirement(
            GraphRelationalMutationRow owner
        )
        {
            if (HasRetirement(owner))
            {
                return;
            }

            var snapshot = new GraphRelationalMutationRow(owner.Source, owner.Values, _execution);
            var retained = false;

            try
            {
                _execution.Retain(1);
                retained = true;
                _retirements.Add(snapshot);
            }
            catch
            {
                snapshot.Dispose();

                if (retained)
                {
                    _execution.Release(1);
                }

                throw;
            }
        }

        private static bool SameStoredPoint(
            GraphRelationalMutationRow first,
            GraphRelationalMutationRow second
        )
        {
            if (!ReferenceEquals(first.Source, second.Source))
            {
                return false;
            }

            var coordinates = first.Source.Metadata.FindPrimaryKey()
                    ?.Properties
                ?? throw GraphRelationalMutationRows.Invariant("A lifecycle witness has no physical primary locator.");

            // WHY: Both coordinates are genuine detached stored before-images from this
            // same protected frame. Exact representation proves reuse; caller aliases are
            // never compared here, and a different representation grants no reuse authority.
            // WHY: Keep ordered index access to compare native stored coordinates in their existing order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < coordinates.Count; index++)
            {
                var coordinate = coordinates[index];
                if (!SameStoredValue(coordinate, first.Value(coordinate), second.Value(coordinate)))
                {
                    return false;
                }
            }

            return true;
        }

        // WHY: Host callbacks can move or replace a row without changing its logical lookup key.
        // Compare detached provider values, including binary contents, before reusing a protected image.
        internal static bool SameStoredValue(
            IProperty property,
            object? before,
            object? after
        )
        {
            var left = Provider(property, before);
            var right = Provider(property, after);

            return left is byte[] binary && right is byte[] other
                ? binary
                    .AsSpan()
                    .SequenceEqual(other)
                : Equals(left, right);
        }

        // WHY: A mapped column value carries the CLR type of its EF Core property; EF Core and ADO.NET exchange it as
        // object.
        private static object? Provider(
            IProperty property,
            object? value
        ) => property.GetRelationalTypeMapping()
            .Converter is { } converter
            ? converter.ConvertToProvider(value)
            : value;

        private sealed record Transition(
            GraphRelationalMutationRow? Before,
            GraphRelationalMutationRow? After
        );
    }
}
