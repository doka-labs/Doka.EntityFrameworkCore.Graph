namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Classifies directed named inputs in arrival order against one protected page of actual owners.</summary>
internal sealed class GraphNamedEdgeBatch<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    private const int Capacity = 128;
    private readonly HashSet<TNodeKey> _available = [];
    private readonly GraphMutationBinding<TGraphKey> _binding;
    private readonly GraphRelationalMutationTable _edges;
    private readonly IProperty _from;
    private readonly List<(TEdgeKey Key, EdgeInput<TNodeKey> Structure)> _inputs = [];
    private readonly IProperty _node;
    private readonly IProperty _nodeScope;
    private readonly GraphRelationalMutationTable _nodes;
    private readonly Dictionary<TEdgeKey, (TNodeKey From, TNodeKey To)> _originals = [];
    private readonly GraphIndependentEdgePlan _plan;
    private readonly ISqlGenerationHelper _sql;
    private readonly IProperty _to;
    private readonly IGraphNamedEdgeTransport _transport;

    private GraphNamedEdgeBatch(
        GraphMutationBinding<TGraphKey> binding,
        IGraphNamedEdgeTransport transport,
        GraphIndependentEdgePlan plan,
        GraphSourceDescriptor nodes,
        IProperty nodeScope,
        IProperty node,
        IProperty from,
        IProperty to
    )
    {
        _binding = binding;
        _transport = transport;
        _plan = plan;
        _sql = binding.Context.GetService<ISqlGenerationHelper>();
        _edges = new GraphRelationalMutationTable(plan.Source.Metadata, _sql);
        _nodes = new GraphRelationalMutationTable(nodes.Metadata, _sql);
        _nodeScope = nodeScope;
        _node = node;
        _from = from;
        _to = to;
    }

    internal GraphIndependentEdgePlan Plan => _plan;
    internal long Added { get; private set; }
    internal long Present { get; private set; }

    /// <summary>Admits plain directed integer coordinates and no caller-supplied payload claims.</summary>
    internal static GraphNamedEdgeBatch<TGraphKey, TNodeKey, TEdgeKey>? TryCreate(
        GraphMutationBinding<TGraphKey> binding,
        GraphExecutionScope execution,
        bool directEffects,
        IGraphNamedEdgeTransport transport
    )
    {
        var definition = binding.Descriptor;

        if (definition.Kind is not GraphKind.Directed
            || GraphIndependentEdgePlan.Resolve(binding, execution, directEffects) is not { } plan
            || plan.Source.EdgeKind is not null
            || GraphIndependentEdgePlan.Scalar(plan.Source.SourceKey) is not { } from
            || GraphIndependentEdgePlan.Scalar(plan.Source.TargetKey) is not { } to
            || definition.Sources.Count(source => source.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode) != 1)
        {
            return null;
        }

        var nodes = definition.Sources.Single(source =>
            source.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode);

        if (GraphIndependentEdgePlan.Scalar(nodes.GraphKey) is not { } scope
            || GraphIndependentEdgePlan.Scalar(nodes.Key) is not { } node
            || nodes.Metadata.BaseType is not null
            || nodes
                .Metadata
                .GetDerivedTypes()
                .Any()
            || GraphModelFactSelection.ImplicitPresenceProperties(nodes.Metadata)
                .Count
            != 0
            || nodes
                .Metadata
                .GetTableMappings()
                .Count()
            != 1
            || nodes
                .Metadata
                .GetTableMappings()
                .Single()
                .Table
                .EntityTypeMappings
                .Count()
            != 1)
        {
            return null;
        }

        // WHY: Assign only the four structural columns. Preserve the authoritative creation contract
        // for generated keys, missing required payloads and shared coordinate assignments.
        HashSet<IProperty> assigned = [plan.Graph, plan.Edge, from, to];

        if (assigned.Count != 4
            || plan.Source.CreationProperties.Any(column => assigned.Contains(column.Property.Metadata)
                ? !column.CanAssignForNativeInsert
                : !column.CanOmitForNativeInsert)
            || !assigned.All(property =>
                plan.Source.CreationProperties.Any(item => item.Property.Metadata == property)))
        {
            return null;
        }

        return new GraphNamedEdgeBatch<TGraphKey, TNodeKey, TEdgeKey>(
            binding,
            transport,
            plan,
            nodes,
            scope,
            node,
            from,
            to);
    }

    /// <summary>Returns true when the bounded page is ready for application.</summary>
    internal bool Append(
        TEdgeKey key,
        EdgeInput<TNodeKey> structure
    )
    {
        _inputs.Add((key, structure));

        return _inputs.Count == Capacity;
    }

    internal async Task FlushAsync(
        CancellationToken cancellationToken
    )
    {
        if (_inputs.Count == 0)
        {
            return;
        }

        _available.Clear();
        _originals.Clear();
        var query = EdgeQuery();
        await _transport
            .ReadNamedAsync(query, CaptureEdge, cancellationToken)
            .ConfigureAwait(false);

        await _transport
            .ReadNamedAsync(NodeQuery(), CaptureNode, cancellationToken)
            .ConfigureAwait(false);

        var insert = PlanInsert(cancellationToken);

        if (insert is not null)
        {
            var affected = await _transport
                .InsertNamedAsync(insert, cancellationToken)
                .ConfigureAwait(false);

            if (affected != _inputs.Count)
            {
                throw GraphRelationalMutationRows.Invariant("The named insertion lost a protected original.");
            }

            // WHY: Native output order and generated defaults provide no correlation guarantee.
            // Re-read by the actual supplied key and check both endpoints before publishing a receipt.
            _originals.Clear();
            await _transport
                .ReadNamedAsync(query, CaptureEdge, cancellationToken)
                .ConfigureAwait(false);

            // WHY: The page list is indexable; the index loop follows the loop rule for indexable
            // collections that are not arrays.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < _inputs.Count; index++)
            {
                var (key, structure) = _inputs[index];

                if (!_originals.TryGetValue(key, out var actual)
                    || !actual.Equals((structure.Source, structure.Target)))
                {
                    throw GraphRelationalMutationRows.Invariant("A named insertion changed its protected structure.");
                }
            }

            Added = checked(Added + affected);
        }

        _inputs.Clear();
    }

    private GraphNamedEdgeCommand? PlanInsert(
        CancellationToken cancellationToken
    )
    {
        var count = 0;

        for (var index = 0; index < _inputs.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (key, structure) = _inputs[index];
            var kind = _binding.ResolveKind(structure);

            if (!_available.Contains(structure.Source)
                || !_available.Contains(structure.Target))
            {
                throw new GraphReferenceException(GraphReferenceRole.Node, "A required endpoint node is absent.");
            }

            _binding.Descriptor.Rules.ValidateEdge(
                kind,
                EqualityComparer<TNodeKey>.Default.Equals(
                    structure.Source,
                    structure.Target));

            var endpoints = (structure.Source, structure.Target);
            if (_originals.TryAdd(key, endpoints))
            {
                // WHY: Compact missing originals in place without reordering first occurrences.
                _inputs[count++] = (key, structure);
            }
            else if (_originals[key]
                .Equals(endpoints))
            {
                Present = checked(Present + 1);
            }
            else
            {
                if (_transport.ResolveStoredEndpoints)
                {
                    // WHY: The native point writer checks the stored principals and self-loop policy
                    // before reporting a conflicting claim. The portable writer compares keys directly.
                    var stored = _originals[key];
                    if (!_available.Contains(stored.From)
                        || !_available.Contains(stored.To))
                    {
                        throw new GraphReferenceException(
                            GraphReferenceRole.Node,
                            "A stored original endpoint is absent from its actual current graph population.");
                    }

                    _binding.Descriptor.Rules.ValidateEdge(
                        EdgeKind.Directed,
                        EqualityComparer<TNodeKey>.Default.Equals(stored.From, stored.To));
                }

                throw new GraphMutationRejectedException(
                    GraphMutationRejectionReason.IdentityConflict,
                    "The named edge already has different endpoints.");
            }
        }

        _inputs.RemoveRange(count, _inputs.Count - count);

        return count == 0
            ? null
            : InsertCommand();
    }

    private GraphNamedEdgeCommand NodeQuery()
    {
        var command = new GraphNamedEdgeCommand(_sql);
        var graph = command.Bind(_nodeScope, _binding.Graph.Key);
        var keys = new List<string>(_inputs.Count * 2);

        for (var index = 0; index < _inputs.Count; index++)
        {
            var structure = _inputs[index].Structure;
            Include(structure.Source);
            Include(structure.Target);
        }

        if (_transport.ResolveStoredEndpoints)
        {
            foreach (var stored in _originals.Values)
            {
                Include(stored.From);
                Include(stored.To);
            }
        }

        _available.Clear();
        command.Text = $$"""
            SELECT {{_nodes.Column(_node)}} FROM {{_nodes.Address}}
            WHERE {{_nodes.Column(_nodeScope)}} = {{graph}}
            AND {{_nodes.Column(_node)}} IN ({{string.Join(", ", keys)}})
            """;

        return command;

        void Include(
            TNodeKey key
        )
        {
            if (_available.Add(key))
            {
                keys.Add(command.Bind(_node, key));
            }
        }
    }

    private GraphNamedEdgeCommand EdgeQuery()
    {
        var command = new GraphNamedEdgeCommand(_sql);
        var graph = command.Bind(_plan.Graph, _binding.Graph.Key);
        var keys = new string[_inputs.Count];

        for (var index = 0; index < keys.Length; index++)
        {
            keys[index] = command.Bind(_plan.Edge, _inputs[index].Key);
        }

        var key = _edges.Column(_plan.Edge);
        command.Text = $$"""
            SELECT {{key}}, {{_edges.Column(_from)}}, {{_edges.Column(_to)}} FROM {{_edges.Address}}
            WHERE {{_edges.Column(_plan.Graph)}} = {{graph}} AND {{key}} IN ({{string.Join(", ", keys)}})
            """;

        return command;
    }

    private GraphNamedEdgeCommand InsertCommand()
    {
        var command = new GraphNamedEdgeCommand(_sql);
        var graph = command.Bind(_plan.Graph, _binding.Graph.Key);
        var rows = new string[_inputs.Count];

        for (var index = 0; index < rows.Length; index++)
        {
            var (key, structure) = _inputs[index];
            var edge = command.Bind(_plan.Edge, key);
            var from = command.Bind(_from, structure.Source);
            var to = command.Bind(_to, structure.Target);
            rows[index] = $$"""({{graph}}, {{edge}}, {{from}}, {{to}})""";
        }

        command.Text = $$"""
            INSERT INTO {{_edges.Address}} ({{_edges.Column(_plan.Graph)}}, {{_edges.Column(_plan.Edge)}},
                {{_edges.Column(_from)}}, {{_edges.Column(_to)}})
            VALUES {{string.Join(", ", rows)}}
            """;

        return command;
    }

    private void CaptureNode(
        DbDataReader reader
    )
    {
        if (!_available.Add((TNodeKey)GraphRelationalMappedReader.ReadValue(reader, 0, _node)!))
        {
            throw GraphRelationalMutationRows.Invariant("One endpoint resolves to different physical nodes.");
        }
    }

    private void CaptureEdge(
        DbDataReader reader
    )
    {
        var key = (TEdgeKey)GraphRelationalMappedReader.ReadValue(reader, 0, _plan.Edge)!;
        var source = (TNodeKey)GraphRelationalMappedReader.ReadValue(reader, 1, _from)!;
        var target = (TNodeKey)GraphRelationalMappedReader.ReadValue(reader, 2, _to)!;

        if (!_originals.TryAdd(key, (source, target)))
        {
            throw GraphRelationalMutationRows.Invariant("One named identity resolves to different physical owners.");
        }
    }
}
