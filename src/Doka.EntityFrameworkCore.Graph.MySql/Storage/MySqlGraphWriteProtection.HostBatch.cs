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

        var firstEdge = FirstHostBatchEdge(plan, edge);

        if (firstEdge == plan.Entries.Count
            || (removal && (population is not null || plan.Entries.Count != 1)))
        {
            return null;
        }

        var sample = plan.Entries[firstEdge];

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

            if (HostBatchEdgeStart(entry, sample, shape, removal) is not { } start)
            {
                return null;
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
            edgeCount);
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
            || node.Metadata.FindPrimaryKey()
                ?.Properties is not [var inventory, var id]
            || inventory != nodeGraph
            || id != key
            || edge.Metadata.FindPrimaryKey()
                ?.Properties is not [var scope, var first, var second]
            || scope != edgeGraph
            || first != from
            || second != to
            || (Descriptor.Adjacency is null
                && (TryRequireSourceScope(node) is null || TryRequireSourceScope(edge) is null))
            || HostCollation(node, nodeGraph) is not { } graphCollation
            || HostCollation(edge, edgeGraph) != graphCollation
            || HostCollation(node, key) is not { } keyCollation
            || HostCollation(edge, from) != keyCollation
            || HostCollation(edge, to) != keyCollation)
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
            keyCollation);
    }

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
        GraphSourceDescriptor edge
    )
    {
        // WHY: Principals can precede the edge block. Locate its first record without
        // allocating an enumerator or a predicate closure on the single-edge path.
        var firstEdge = 0;

        while (firstEdge < plan.Entries.Count
            && plan.Entries[firstEdge].EntityType != edge.Metadata)
        {
            firstEdge++;
        }

        return firstEdge;
    }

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
                || (property.ClrType != typeof(string) && property.ClrType != typeof(int)))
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
        && entry.Value(shape.Key, original: false) is string;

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
        && entry.Value(shape.To, original: removal) is string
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
                return HostTextKey(key) is { } property && HostCollation(source, property) is not null;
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

    private string? HostCollation(
        GraphSourceDescriptor source,
        IProperty property
    ) => RequireSourceColumns(source)
            ?.RequireSource(Frame, Descriptor, source, property) is
        {
            DataType: "varchar", CharacterSet: "utf8mb4", Nullable: false,
        } column
        ? column.Collation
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
        string KeyCollation
    );
}
