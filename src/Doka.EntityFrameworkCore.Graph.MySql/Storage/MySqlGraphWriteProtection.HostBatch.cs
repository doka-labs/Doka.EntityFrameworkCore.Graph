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

        GraphAdjacencySetPopulation? population = null;

        if (Descriptor.Adjacency is not null)
        {
            population = GraphAdjacencySetPopulation.TryCreate(
                Descriptor,
                Frame.Lease.Context.GetService<ISqlGenerationHelper>(),
                currentRead: true);

            if (population is null
                || population.OriginalSource != edge
                || GenerationState.TargetGeneration is not null
                || GenerationState.Generations.Any(GenerationState.IsPartialOnlineGeneration))
            {
                return null;
            }
        }

        // WHY: Principals can precede the edge block. Locate its first record without
        // allocating an enumerator or a predicate closure on the single-edge path.
        var firstEdge = 0;

        while (firstEdge < plan.Entries.Count
            && plan.Entries[firstEdge].EntityType != edge.Metadata)
        {
            firstEdge++;
        }

        if (firstEdge == plan.Entries.Count
            || (removal && (population is not null || plan.Entries.Count != 1)))
        {
            return null;
        }

        var sample = plan.Entries[firstEdge];
        MySqlGraphWriterSourceQuery.ValidatePhysicalShape(sample.EntityType);
        var payload = sample
            .Properties
            .Where(property => !property.IsPrimaryKey() && sample.IsWritten(property))
            .ToArray();

        if (payload.Length > 16
            || payload.Any(property =>
                property.GetRelationalTypeMapping()
                    .Converter is not null
                || (property.ClrType != typeof(string) && property.ClrType != typeof(int))))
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
                && entry.EntityType == node.Metadata)
            {
                // WHY: Only the domain is shared. Each node keeps its independent native point
                // proof, lifecycle observation and publication, even when it is also an endpoint.
                if (entry.State is not EntityState.Added
                    || entry.AdjacencyBindings is not [var owner]
                    || owner.Source != node
                    || owner.Definition != Descriptor
                    || owner.Properties[nodeGraph] != nodeGraph
                    || owner.Properties[key] != key
                    || !entry.IsWritten(nodeGraph)
                    || entry.IsUnknown(nodeGraph)
                    || entry.Value(nodeGraph, original: false) is not string domain
                    || domain != graph
                    || !entry.IsWritten(key)
                    || entry.IsUnknown(key)
                    || entry.Value(key, original: false) is not string)
                {
                    return null;
                }

                continue;
            }

            if (entry.State
                != (removal
                    ? EntityState.Deleted
                    : EntityState.Added)
                || entry.EntityType != edge.Metadata
                || entry.AdjacencyBindings is not [var binding]
                || binding.Source != edge
                || binding.Definition != Descriptor
                || binding.Properties[edgeGraph] != edgeGraph
                || binding.Properties[from] != from
                || binding.Properties[to] != to
                || (!removal && (!entry.IsWritten(edgeGraph) || !entry.IsWritten(from) || !entry.IsWritten(to)))
                || entry.Value(edgeGraph, original: removal) is not string value
                || value != graph
                || entry.Value(from, original: removal) is not string start
                || entry.Value(to, original: removal) is not string
                || !SameWrittenProperties(sample, entry))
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
            SourceWitnesses.ModelTable(node.Metadata),
            edgeGraph,
            nodeGraph,
            from,
            to,
            key,
            keyCollation,
            graph,
            commonSource,
            payload,
            population,
            plan,
            firstEdge,
            edgeCount);
    }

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
                    && HostCollation(source, property) is not null;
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
}
