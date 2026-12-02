namespace Doka.EntityFrameworkCore.Graph;

internal abstract partial class GraphRelationalCoordinateReadSession
{
    private static List<GraphKeyComponentDescriptor> CoordinateFamily(
        GraphModelDescriptor definition,
        GraphKeyComponentDescriptor selected
    )
    {
        List<GraphKeyDescriptor> graph = [];
        List<GraphKeyDescriptor> nodes = [];
        List<GraphKeyDescriptor> edges = [];

        // WHY: Inspect the indexed source description before gathering each source's native coordinate family.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < definition.Sources.Count; index++)
        {
            AddSourceKeys(definition.Sources[index], selected, graph, nodes, edges);
        }

        // WHY: Ordinary structural work must not read or validate unselected temporal feature owners.
        // An explicit feature read selects its own component and joins only that additional native domain.
        List<GraphKeyComponentDescriptor> results = [];
        Gather(graph, selected, results);
        Gather(nodes, selected, results);
        Gather(edges, selected, results);

        if (results.Count != 0)
        {
            return results;
        }

        GatherRules(definition, selected, results);

        return results.Count == 0
            ? throw DomainConflict()
            : results;
    }

    private static void AddSourceKeys(
        GraphSourceDescriptor source,
        GraphKeyComponentDescriptor selected,
        List<GraphKeyDescriptor> graph,
        List<GraphKeyDescriptor> nodes,
        List<GraphKeyDescriptor> edges
    )
    {
        var structural = source.Kind is GraphSourceKind.Instance
            or GraphSourceKind.Node
            or GraphSourceKind.HostNode
            or GraphSourceKind.Edge;

        if (structural || Contains(source.GraphKey, selected))
        {
            Add(graph, source.GraphKey);
        }

        if (source.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode)
        {
            Add(nodes, source.Key);
        }
        else if (source.Kind is GraphSourceKind.Edge)
        {
            Add(edges, source.Key);
            Add(nodes, source.SourceKey);
            Add(nodes, source.TargetKey);
        }

        // WHY: Inspect indexed source roles while preserving their structural and selected-key domain checks.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var roleIndex = 0; roleIndex < source.Roles.Count; roleIndex++)
        {
            var role = source.Roles[roleIndex];

            if (!structural
                && !Contains(role.KeyBinding, selected))
            {
                continue;
            }

            // WHY: Only selected feature-owner roles extend node or edge domains; other roles add no family.
            var family = role.Kind switch
            {
                GraphRoleKind.WindowNodeOwner or GraphRoleKind.RecurrenceNodeOwner => nodes,
                GraphRoleKind.WindowEdgeOwner
                    or GraphRoleKind.RecurrenceEdgeOwner
                    or GraphRoleKind.DurationEdgeOwner => edges,
                _ => null,
            };

            if (family is not null)
            {
                Add(family, role.KeyBinding);
            }
        }
    }

    private static void GatherRules(
        GraphModelDescriptor definition,
        GraphKeyComponentDescriptor selected,
        List<GraphKeyComponentDescriptor> results
    )
    {
        // WHY: Rule identities are local to their declared recurrence source. Its exception owners
        // share that native domain, but unrelated rules and ordinary structural reads do not.
        foreach (var recurrence in definition.Sources.Where(source => source.Kind is GraphSourceKind.Recurrence))
        {
            List<GraphKeyDescriptor> rules = [];

            foreach (var role in recurrence.Roles.Where(role => role.Kind is GraphRoleKind.RecurrenceRuleKey))
            {
                Add(rules, role.KeyBinding);
            }

            // WHY: Inspect the indexed source inventory for owners of this recurrence's rule domain.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var sourceIndex = 0; sourceIndex < definition.Sources.Count; sourceIndex++)
            {
                var source = definition.Sources[sourceIndex];
                foreach (var role in source.Roles.Where(role => role.Kind is GraphRoleKind.WindowRuleOwner
                    && StringComparer.Ordinal.Equals(role.RelatedSource, recurrence.Path)))
                {
                    Add(rules, role.KeyBinding);
                }
            }

            Gather(rules, selected, results);
        }
    }

    private static bool Contains(
        GraphKeyDescriptor? key,
        GraphKeyComponentDescriptor selected
    ) => key?.Components.Any(component => ReferenceEquals(component, selected)) is true;

    private static void Add(
        List<GraphKeyDescriptor> keys,
        GraphKeyDescriptor? key
    )
    {
        if (key is not null)
        {
            keys.Add(key);
        }
    }

    private static void Gather(
        List<GraphKeyDescriptor> family,
        GraphKeyComponentDescriptor selected,
        List<GraphKeyComponentDescriptor> result
    )
    {
        if (family.All(key => key.Components.All(component => !ReferenceEquals(component, selected))))
        {
            return;
        }

        // WHY: Check each indexed family key against the selected component before adding its coordinate.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < family.Count; index++)
        {
            var key = family[index];

            if (selected.Index >= key.Components.Count
                || key.Components[selected.Index].ClrType != selected.ClrType)
            {
                throw DomainConflict();
            }

            var component = key.Components[selected.Index];

            if (!result.Contains(component))
            {
                result.Add(component);
            }
        }
    }

    protected static bool SameAsciiIdentifier(
        string first,
        string second
    )
    {
        if (first.Length != second.Length)
        {
            return false;
        }

        for (var index = 0; index < first.Length; index++)
        {
            var left = first[index];
            var right = second[index];
            left = left is >= 'a' and <= 'z'
                ? (char)(left - ('a' - 'A'))
                : left;

            right = right is >= 'a' and <= 'z'
                ? (char)(right - ('a' - 'A'))
                : right;

            if (left != right)
            {
                return false;
            }
        }

        return true;
    }

    protected static GraphQueryException DomainConflict() => new(
        GraphQueryFailureReason.UnsupportedCombination,
        "The actual native coordinate family and workspace do not share a qualified lossless equality domain.");
}
