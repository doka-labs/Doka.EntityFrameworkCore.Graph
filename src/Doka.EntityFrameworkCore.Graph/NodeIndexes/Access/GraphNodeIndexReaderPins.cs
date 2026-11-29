namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Prevents a Host rental from deleting generations retained by its own readers.</summary>
/// <remarks>Other work units are protected by the native read view held for the complete read/page operation.</remarks>
internal static class GraphNodeIndexReaderPins<TGraphKey, TNodeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
{
    private static readonly ConditionalWeakTable<DbContext, Owner> s_owners = new();

    internal static IDisposable Retain(
        GraphNodeIndexBinding<TGraphKey, TNodeKey> binding,
        Guid generation
    )
    {
        var owner = s_owners.GetValue(binding.Host.Context, static _ => new Owner());

        lock (owner.Gate)
        {
            var generations = Generations(owner, binding);

            if (!generations.TryGetValue(generation, out var entry))
            {
                entry = new Entry();
                generations.Add(generation, entry);
            }

            entry.Readers = checked(entry.Readers + 1);

            return new Lease(owner, generations, generation, entry);
        }
    }

    internal static void RequireQuiescent(
        GraphNodeIndexBinding<TGraphKey, TNodeKey> binding,
        Guid? generation
    )
    {
        if (HasRetainedReaders(binding, generation))
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.InvalidRequest,
                "Dispose the retained index readers before deleting their generation in the same Host rental.");
        }
    }

    internal static bool HasReaders(
        GraphNodeIndexBinding<TGraphKey, TNodeKey> binding,
        Guid generation
    ) => HasRetainedReaders(binding, generation);

    private static bool HasRetainedReaders(
        GraphNodeIndexBinding<TGraphKey, TNodeKey> binding,
        Guid? generation
    )
    {
        if (!s_owners.TryGetValue(binding.Host.Context, out var owner))
        {
            return false;
        }

        lock (owner.Gate)
        {
            var generations = Generations(owner, binding);
            return generation is { } selected
                ? generations.TryGetValue(selected, out var entry) && entry.Readers > 0
                : generations.Values.Any(static entry => entry.Readers > 0);
        }
    }

    private static Dictionary<Guid, Entry> Generations(
        Owner owner,
        GraphNodeIndexBinding<TGraphKey, TNodeKey> binding
    )
    {
        binding.Validate();

        if (owner.ContextId != binding.Host.Context.ContextId)
        {
            owner.Indexes.Clear();
            owner.ContextId = binding.Host.Context.ContextId;
        }

        if (!owner.Indexes.TryGetValue(binding.Descriptor, out var graphs))
        {
            graphs = new Dictionary<TGraphKey, Dictionary<Guid, Entry>>(binding.GraphEquality());
            owner.Indexes.Add(binding.Descriptor, graphs);
        }

        if (!graphs.TryGetValue(binding.Graph.Key, out var generations))
        {
            generations = new Dictionary<Guid, Entry>();
            graphs.Add(binding.Graph.Key, generations);
        }

        return generations;
    }

    private sealed class Owner
    {
        internal Lock Gate { get; } = new();
        internal DbContextId ContextId { get; set; }

        internal Dictionary<GraphNodeIndexDescriptor, Dictionary<TGraphKey, Dictionary<Guid, Entry>>> Indexes { get; }
            = new();
    }

    private sealed class Entry
    {
        internal int Readers { get; set; }
    }

    private sealed class Lease : IDisposable
    {
        private readonly Guid _generation;
        private readonly Dictionary<Guid, Entry> _generations;
        private readonly Owner _owner;
        private Entry? _entry;

        internal Lease(
            Owner owner,
            Dictionary<Guid, Entry> generations,
            Guid generation,
            Entry entry
        )
        {
            _owner = owner;
            _generations = generations;
            _generation = generation;
            _entry = entry;
        }

        public void Dispose()
        {
            Release();
            GC.SuppressFinalize(this);
        }

        // WHY: A forgotten reader must not leave an unreachable generation pin for the rest of a long Host rental.
        ~Lease()
        {
            Release();
        }

        private void Release()
        {
            lock (_owner.Gate)
            {
                if (_entry is not { } entry)
                {
                    return;
                }

                _entry = null;
                entry.Readers--;

                if (entry.Readers is 0)
                {
                    _generations.Remove(_generation);
                }
            }
        }
    }
}
