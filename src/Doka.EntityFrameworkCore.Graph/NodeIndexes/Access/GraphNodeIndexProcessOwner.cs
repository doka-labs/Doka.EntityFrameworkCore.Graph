namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Keeps explicitly activated process generations inside one actual Host context rental.</summary>
internal static class GraphNodeIndexProcessOwner<TGraphKey, TNodeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
{
    private static readonly ConditionalWeakTable<DbContext, ContextOwner> s_contexts = new();

    internal static Slot Get(
        GraphNodeIndexBinding<TGraphKey, TNodeKey> binding
    )
    {
        binding.Validate();
        var owner = s_contexts.GetValue(binding.Host.Context, static _ => new ContextOwner());

        // WHY: DbContext is not concurrently usable; the complete rental ID also excludes pooled-context reuse.
        if (owner.ContextId != binding.Host.Context.ContextId)
        {
            owner.Definitions.Clear();
            owner.ContextId = binding.Host.Context.ContextId;
        }

        if (!owner.Definitions.TryGetValue(binding.Descriptor, out var graphs))
        {
            graphs = new Dictionary<TGraphKey, Slot>(binding.GraphEquality());
            owner.Definitions.Add(binding.Descriptor, graphs);
        }

        if (!graphs.TryGetValue(binding.Graph.Key, out var slot))
        {
            slot = new Slot();
            graphs.Add(binding.Graph.Key, slot);
        }

        return slot;
    }

    internal static void Clear(
        GraphNodeIndexBinding<TGraphKey, TNodeKey> binding,
        GraphRelationalReadSession session
    )
    {
        var slot = Get(binding);
        var previous = slot.Generation;
        var previousRevision = slot.Revision;
        session.MutationBoundary?.RegisterProcessPublication(() =>
        {
            slot.Generation = previous;
            slot.Revision = previousRevision;
        });

        slot.Generation = null;
        slot.Revision = null;
    }

    internal sealed class Slot
    {
        internal IGraphNodeIndexProcessGeneration? Generation { get; set; }
        internal Guid? Revision { get; set; }
    }

    private sealed class ContextOwner
    {
        internal DbContextId ContextId { get; set; }
        internal Dictionary<GraphNodeIndexDescriptor, Dictionary<TGraphKey, Slot>> Definitions { get; } = new();
    }
}
