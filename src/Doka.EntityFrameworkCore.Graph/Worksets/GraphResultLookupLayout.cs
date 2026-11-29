namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Names the complete tuple purposes consumed by the existing installed result roles.</summary>
internal static class GraphResultLookupLayout
{
    /// <summary>Collects the role's real purpose union from mutable definition metadata.</summary>
    internal static List<IReadOnlyList<string>> Tuples(
        IReadOnlyEntityType row,
        int role,
        GraphBoundDefinition definition
    )
    {
        var edges = definition
            .Sources
            .Where(source => source.Kind is GraphSourceKind.Edge)
            .ToArray();

        var temporalNodes = definition.Sources.Any(source =>
            source.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode
            && Temporal(source.Path, source.Roles.Select(member => member.Kind)));

        var temporalEdges = edges.Any(source => Temporal(source.Path, source.Roles.Select(member => member.Kind)));

        return Tuples(row, role, edges.Length != 0, definition.IsMultigraph, temporalNodes, temporalEdges);

        bool Temporal(
            string path,
            IEnumerable<GraphRoleKind> roles
        ) => roles.Any(kind => kind is GraphRoleKind.ValidityStart or GraphRoleKind.ValidityPresence)
            || definition.Sources.Any(child => child.Owner?.Path == path
                && child.Kind is GraphSourceKind.Window or GraphSourceKind.Recurrence);
    }

    /// <summary>Reconstructs the same tuple purposes from ordinary or generated runtime metadata.</summary>
    internal static List<IReadOnlyList<string>> Tuples(
        IReadOnlyEntityType row,
        int role,
        GraphModelDescriptor definition
    )
    {
        var edges = definition
            .Sources
            .Where(source => source.Kind is GraphSourceKind.Edge)
            .ToArray();

        var temporalNodes = definition.Sources.Any(source =>
            source.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode
            && Temporal(source.Path, source.Roles.Select(member => member.Kind)));

        var temporalEdges = edges.Any(source => Temporal(source.Path, source.Roles.Select(member => member.Kind)));

        return Tuples(row, role, edges.Length != 0, definition.IsMultigraph, temporalNodes, temporalEdges);

        bool Temporal(
            string path,
            IEnumerable<GraphRoleKind> roles
        ) => roles.Any(kind => kind is GraphRoleKind.ValidityStart or GraphRoleKind.ValidityPresence)
            || definition.Sources.Any(child => child.OwnerPath == path
                && child.Kind is GraphSourceKind.Window or GraphSourceKind.Recurrence);
    }

    /// <summary>Keeps maximal qualified tuples while preserving stable original purpose positions.</summary>
    internal static IReadOnlyList<int> Covers(
        IReadOnlyList<IReadOnlyList<string>> tuples,
        IReadOnlyList<bool> eligible
    )
    {
        if (tuples.Count != eligible.Count)
        {
            throw new ArgumentException(
                "Every complete lookup tuple requires its own qualification.",
                nameof(eligible));
        }

        var selected = new List<int>();

        for (var index = 0; index < tuples.Count; index++)
        {
            if (!eligible[index])
            {
                continue;
            }

            var covered = false;

            // WHY: Stop at the first eligible wider or earlier tuple that covers this exact lookup prefix.
            // ReSharper disable once LoopCanBeConvertedToQuery
            for (var candidate = 0; candidate < tuples.Count; candidate++)
            {
                // WHY: A wider unqualified tuple cannot replace a usable shorter index. Equal
                // duplicates retain their first purpose position so physical names remain stable.
                if (eligible[candidate]
                    && (tuples[candidate].Count > tuples[index].Count || candidate < index)
                    && GraphIndexReconciler.HasMatchingPrefix(tuples[candidate], tuples[index], StringComparer.Ordinal))
                {
                    covered = true;
                    break;
                }
            }

            if (!covered)
            {
                selected.Add(index);
            }
        }

        return selected;
    }

    /// <summary>Uses one finite per-table name for each purpose's stable inventory position.</summary>
    internal static string Name(
        int index
    ) => "DokaLookup" + index.ToString(CultureInfo.InvariantCulture);

    private static List<IReadOnlyList<string>> Tuples(
        IReadOnlyEntityType row,
        int role,
        bool hasEdges,
        bool multigraph,
        bool temporalNodes,
        bool temporalEdges
    )
    {
        var node = Columns("K");
        var pairs = Columns("O")
            .Concat(node)
            .ToArray();

        var edge = Columns("S")
            .Concat(Columns("T"))
            .Concat(
                multigraph
                    ? Columns("E")
                    : [])
            .Append("Kind")
            .ToArray();

        var temporalEdge = multigraph
            ? Columns("E")
            : edge;

        var tuples = new List<IReadOnlyList<string>>();

        if (role is 0 or 2)
        {
            tuples.Add(node);
            tuples.Add(pairs);

            if (hasEdges)
            {
                tuples.Add(edge);
                tuples.Add(
                    edge
                        .Concat(pairs)
                        .ToArray());
            }
        }
        else
        {
            tuples.Add(node);
        }

        if (temporalEdges
            && ((role == 0 && !temporalNodes) || (role == 1 && temporalNodes))
            && tuples.All(tuple => !tuple.SequenceEqual(temporalEdge)))
        {
            tuples.Add(temporalEdge);
        }

        return tuples;

        string[] Columns(
            string prefix
        ) => row
            .GetProperties()
            .Where(property =>
                property.Name.StartsWith(prefix, StringComparison.Ordinal)
                && int.TryParse(property.Name.AsSpan(prefix.Length), out _))
            .OrderBy(property => int.Parse(property.Name.AsSpan(prefix.Length), CultureInfo.InvariantCulture))
            .Select(property => property.Name)

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();
    }
}
