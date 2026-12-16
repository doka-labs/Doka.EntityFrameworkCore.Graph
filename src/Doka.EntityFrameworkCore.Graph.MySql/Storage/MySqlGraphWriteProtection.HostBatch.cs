namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphWriteProtection
{
    /// <summary>Qualifies one unfiltered edge table under existing closed native scope receipts.</summary>
    internal HostBatch? BindHostBatch(
        GraphHostMutationPlan plan,
        bool removal = false
    )
    {
        Validate();

        if (BindHostBatchShape() is not { } shape)
        {
            return null;
        }

        var edge = shape.Edge;

        if (!TryBindHostBatchPopulation(edge, out var population))
        {
            return null;
        }

        var state = removal
            ? EntityState.Deleted
            : EntityState.Added;

        var firstEdge = FirstHostBatchEdge(plan, edge, state);
        var removed = removal
            ? []
            : RemovedHostBatchEdges(plan, edge);

        // WHY: One removed edge alone keeps its combined point read. A maintained adjacency withdraws
        // every removed orientation itself, so its removals keep the individual path.
        if ((firstEdge == plan.Entries.Count && removed.Length == 0)
            || (population is not null && (removal || removed.Length != 0))
            || (removal && plan.Entries.Count != 1)
            || (removed.Length == 1 && plan.Entries.Count == 1))
        {
            return null;
        }

        var sample = plan.Entries[Math.Min(firstEdge, plan.Entries.Count - 1)];

        if (HostBatchPayload(sample) is not { } payload)
        {
            return null;
        }

        string? commonSource = null;
        var edgeCount = 0;

        // WHY: The indexable entry list follows the loop rule for collections that are not arrays.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < plan.Entries.Count; index++)
        {
            var entry = plan.Entries[index];

            if (!removal
                && entry.EntityType == shape.Node.Metadata)
            {
                if (!IsHostBatchNodeEntry(entry, shape))
                {
                    return null;
                }

                continue;
            }

            var deleted = !removal && entry.State is EntityState.Deleted;

            if (HostBatchEdgeStart(
                    entry,
                    deleted
                        ? entry
                        : sample,
                    shape,
                    removal || deleted) is not { } start)
            {
                return null;
            }

            if (deleted)
            {
                continue;
            }

            if (edgeCount == 0)
            {
                commonSource = start;
            }
            else if (commonSource != start)
            {
                commonSource = null;
            }

            edgeCount++;
        }

        return new HostBatch(
            this,
            SourceWitnesses.ModelTable(edge.Metadata),
            SourceWitnesses.ModelTable(shape.Node.Metadata),
            shape.EdgeGraph,
            shape.NodeGraph,
            shape.From,
            shape.To,
            shape.Key,
            shape.KeyCollation,
            shape.Graph,
            commonSource,
            payload,
            population,
            plan,
            firstEdge,
            edgeCount,
            removed);
    }

    /// <summary>Binds the node and edge columns of a Host descriptor whose shape a batch can join.</summary>
    private HostBatchShape? BindHostBatchShape()
    {
        // WHY: Structural budgets belong to the existing point algorithm. A join has a different number
        // of observed rows and must not silently change the accounting for those requests.
        if (_acquisitionKind is not AcquisitionKind.Host
            || Descriptor is not
            {
                Kind: GraphKind.Directed, Rules.AllowSelfLoops: true, IsMultigraph: false,
                HostReadProofs.Count: 0, Sources.Count: 3,
            }
            || Frame.Execution.RemainingTransitions is not null
            || Frame.Execution.RemainingRetainedRecords is not null
            || !Descriptor.Sources.Any(source => source.Kind is GraphSourceKind.Instance)
            || !Descriptor.Sources.All(MySqlGraphIdentityFacts.IsPlainHostSource)
            || Descriptor.Sources.FirstOrDefault(source
                => source.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode) is not { } node
            || Descriptor.Sources.FirstOrDefault(source => source.Kind is GraphSourceKind.Edge) is not { } edge
            || edge.EdgeKind is not null
            || HostScopeValues is not [string graph]
            || HostTextKey(node.GraphKey) is not { } nodeGraph
            || HostTextKey(node.Key) is not { } key
            || HostTextKey(edge.GraphKey) is not { } edgeGraph
            || HostTextKey(edge.SourceKey) is not { } from
            || HostTextKey(edge.TargetKey) is not { } to
            || !IsHostBatchNodeKey(node, nodeGraph, key)
            || edge.Metadata.FindPrimaryKey()
                ?.Properties is not [var scope, var first, var second]
            || scope != edgeGraph
            || first != from
            || second != to
            || (Descriptor.Adjacency is null
                && (TryRequireSourceScope(node) is null || TryRequireSourceScope(edge) is null))
            || HostTextColumn(node, nodeGraph) is not { } graphColumn
            || HostTextColumn(edge, edgeGraph) != graphColumn
            || HostTextColumn(node, key) is not { } keyColumn
            || HostTextColumn(edge, from) != keyColumn
            || HostTextColumn(edge, to) != keyColumn
            || !IsStoredUnchanged(graph, graphColumn.Fixed))
        {
            return null;
        }

        return new HostBatchShape(
            node,
            edge,
            graph,
            nodeGraph,
            key,
            edgeGraph,
            from,
            to,
            keyColumn.Collation,
            keyColumn.Fixed);
    }

    /// <summary>Accepts the scoped node key, or a node key that is unique across all graph instances.</summary>
    private static bool IsHostBatchNodeKey(
        GraphSourceDescriptor node,
        IProperty graph,
        IProperty key
    ) => node.Metadata.FindPrimaryKey()
            ?.Properties switch
        {
            [var id] => id == key,
            [var inventory, var id] => inventory == graph && id == key,
            _ => false,
        };

    // WHY: A fixed-length column drops trailing spaces on storage. The batch compares the written operand with
    // the stored value, which only the individual proof can do for such a key under every collation.
    private static bool IsStoredUnchanged(
        string value,
        bool fixedLength
    ) => !fixedLength || !value.EndsWith(' ');

    /// <summary>Binds the adjacency set population an adjacency-backed batch maintains with the edge rows.</summary>
    /// <returns><see langword="false" /> when the adjacency state cannot take a batch.</returns>
    private bool TryBindHostBatchPopulation(
        GraphSourceDescriptor edge,
        out GraphAdjacencySetPopulation? population
    )
    {
        population = null;

        if (Descriptor.Adjacency is null)
        {
            return true;
        }

        population = GraphAdjacencySetPopulation.TryCreate(
            Descriptor,
            Frame.Lease.Context.GetService<ISqlGenerationHelper>(),
            currentRead: true);

        return population is not null
            && population.OriginalSource == edge
            && GenerationState.TargetGeneration is null
            && !GenerationState.Generations.Any(GenerationState.IsPartialOnlineGeneration);
    }

    private static int FirstHostBatchEdge(
        GraphHostMutationPlan plan,
        GraphSourceDescriptor edge,
        EntityState state
    )
    {
        // WHY: Principals can precede the edge block. Locate its first record without
        // allocating an enumerator or a predicate closure on the single-edge path.
        var firstEdge = 0;

        while (firstEdge < plan.Entries.Count
            && (plan.Entries[firstEdge].EntityType != edge.Metadata || plan.Entries[firstEdge].State != state))
        {
            firstEdge++;
        }

        return firstEdge;
    }

    private static int[] RemovedHostBatchEdges(
        GraphHostMutationPlan plan,
        GraphSourceDescriptor edge
    ) => Enumerable
        .Range(0, plan.Entries.Count)
        .Where(index => plan.Entries[index].State is EntityState.Deleted
            && plan.Entries[index].EntityType == edge.Metadata)
        .ToArray();

    /// <summary>Selects the written payload columns, or none when a column cannot be bound natively.</summary>
    private static IProperty[]? HostBatchPayload(
        GraphHostMutationPlan.EntrySnapshot sample
    )
    {
        MySqlGraphWriterSourceQuery.ValidatePhysicalShape(sample.EntityType);
        var payload = sample
            .Properties
            .Where(property => !property.IsPrimaryKey() && sample.IsWritten(property))
            .ToArray();

        return payload.Length > 16
            || payload.Any(property => property.GetRelationalTypeMapping()
                    .Converter is not null
                || (property.ClrType != typeof(string)
                    && property.ClrType != typeof(int)
                    && property.ClrType != typeof(long)))
                ? null
                : payload;
    }

    // WHY: Only the domain is shared. Each node keeps its independent native point
    // proof, lifecycle observation and publication, even when it is also an endpoint.
    private bool IsHostBatchNodeEntry(
        GraphHostMutationPlan.EntrySnapshot entry,
        in HostBatchShape shape
    ) => entry.State is EntityState.Added
        && entry.AdjacencyBindings is [var owner]
        && owner.Source == shape.Node
        && owner.Definition == Descriptor
        && owner.Properties[shape.NodeGraph] == shape.NodeGraph
        && owner.Properties[shape.Key] == shape.Key
        && entry.IsWritten(shape.NodeGraph)
        && !entry.IsUnknown(shape.NodeGraph)
        && entry.Value(shape.NodeGraph, original: false) is string domain
        && domain == shape.Graph
        && entry.IsWritten(shape.Key)
        && !entry.IsUnknown(shape.Key)
        && entry.Value(shape.Key, original: false) is string id
        && IsStoredUnchanged(id, shape.FixedKey);

    /// <summary>Reads the source key of one batchable edge entry.</summary>
    /// <returns>The source key, or <see langword="null" /> when the entry cannot join the batch.</returns>
    private string? HostBatchEdgeStart(
        GraphHostMutationPlan.EntrySnapshot entry,
        GraphHostMutationPlan.EntrySnapshot sample,
        in HostBatchShape shape,
        bool removal
    ) => entry.State
        == (removal
            ? EntityState.Deleted
            : EntityState.Added)
        && entry.EntityType == shape.Edge.Metadata
        && entry.AdjacencyBindings is [var binding]
        && binding.Source == shape.Edge
        && binding.Definition == Descriptor
        && binding.Properties[shape.EdgeGraph] == shape.EdgeGraph
        && binding.Properties[shape.From] == shape.From
        && binding.Properties[shape.To] == shape.To
        && (removal || (entry.IsWritten(shape.EdgeGraph) && entry.IsWritten(shape.From) && entry.IsWritten(shape.To)))
        && entry.Value(shape.EdgeGraph, original: removal) is string value
        && value == shape.Graph
        && entry.Value(shape.From, original: removal) is string start
        && entry.Value(shape.To, original: removal) is string end
        && IsStoredUnchanged(start, shape.FixedKey)
        && IsStoredUnchanged(end, shape.FixedKey)
        && SameWrittenProperties(sample, entry)
            ? start
            : null;

    private static bool SameWrittenProperties(
        GraphHostMutationPlan.EntrySnapshot sample,
        GraphHostMutationPlan.EntrySnapshot entry
    )
    {
        // WHY: Unknown output and differing write masks require independent verification plans.
        // The indexable property list follows the loop rule for collections that are not arrays.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < entry.Properties.Count; index++)
        {
            var property = entry.Properties[index];

            if (entry.IsUnknown(property)
                || entry.IsWritten(property) != sample.IsWritten(property))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Recognizes identical scalar scope operands of a verified Host edge batch.</summary>
    internal bool MatchesStoredBatchScope(
        GraphBinding binding,
        string graph
    )
    {
        // WHY: Identical ASCII operands survive an unconverted utf8mb4 round trip unchanged.
        // Aliases, conversions and all other domains keep the native representability check.
        if (!ReferenceEquals(binding.Descriptor, Descriptor)
            || GraphKey.UntypedValue is not string requested
            || requested != graph
            || !Ascii.IsValid(graph)
            || HostScopeValues is not [string stored]
            || stored != graph
            || Frame.Execution is not
            {
                Observations: null, RemainingTransitions: null, RemainingRetainedRecords: null,
                HasElapsedTimeLimit: false,
            })
        {
            return false;
        }

        foreach (var source in Descriptor.Sources)
        {
            if (source.GraphKey is { } key)
            {
                return HostTextKey(key) is { } property
                    && HostTextColumn(source, property) is { } column
                    && IsStoredUnchanged(graph, column.Fixed);
            }
        }

        return false;
    }

    private static IProperty? HostTextKey(
        GraphKeyDescriptor? key
    ) => key is
        {
            BindingKind: GraphEndpointBindingKind.Direct, Components.Count: 1, Properties: [var property],
            Compose: null, Split: null,
        }
        && key.CanonicalType == typeof(string)
        && property.Metadata.ClrType == typeof(string)
        && property.Metadata.GetRelationalTypeMapping()
            .Converter is null
            ? property.Metadata
            : null;

    private (string Collation, bool Fixed)? HostTextColumn(
        GraphSourceDescriptor source,
        IProperty property
    ) => RequireSourceColumns(source)
            ?.RequireSource(Frame, Descriptor, source, property) is
        {
            DataType: "varchar" or "char", CharacterSet: "utf8mb4", Nullable: false, Collation: { } collation,
        } column
        ? (collation, column.DataType == "char")
        : null;

    private readonly record struct HostBatchShape(
        GraphSourceDescriptor Node,
        GraphSourceDescriptor Edge,
        string Graph,
        IProperty NodeGraph,
        IProperty Key,
        IProperty EdgeGraph,
        IProperty From,
        IProperty To,
        string KeyCollation,
        bool FixedKey
    );
}
