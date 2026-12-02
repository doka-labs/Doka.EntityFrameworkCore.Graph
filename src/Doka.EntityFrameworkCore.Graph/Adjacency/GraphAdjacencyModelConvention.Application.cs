namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphAdjacencyModelConvention
{
    /// <summary>Applies one selected adjacency layout through ordered row, operational and witness phases.</summary>
    private readonly partial struct Application
    {
        private readonly IConventionModel _model;
        private readonly GraphBoundDefinition _definition;
        private readonly GraphBoundAdjacency _adjacency;
        private readonly bool _create;
        private readonly GraphBoundKey _nodeKey;
        private readonly ReadOnlyCollection<IConventionProperty>? _anchor;
        private readonly IReadOnlyList<GraphBoundKeyComponent> _reference;
        private readonly bool _compactNodes;
        private readonly bool _compactOriginals;

        internal Application(
            IConventionModel model,
            GraphBoundDefinition definition,
            GraphBoundAdjacency adjacency,
            IGraphProviderModelPolicy policy,
            bool create
        )
        {
            _model = model;
            _definition = definition;
            _adjacency = adjacency;
            _create = create;
            var node = _adjacency.Endpoints[0].Source;
            _nodeKey = node.Key ?? throw Conflict("An adjacency node source lost its existing key.");
            _anchor = _adjacency.Endpoints.Count == 1
                && _nodeKey.Components.All(component => component.Literal is null)
                    ? NarrowAnchor(node, policy)
                    : null;

            _compactNodes = _adjacency.Declaration.CompactNodes && _anchor is null;
            _reference = _adjacency.Declaration.CompactNodes && _anchor is not null
                ? _anchor
                    .Select((property, index) => new GraphBoundKeyComponent(
                        index,
                        Array.Empty<string>(),
                        property.ClrType,
                        property,
                        null))
                    .ToArray()
                : _nodeKey.Components;

            _compactOriginals = _adjacency.Declaration.CompactOriginals
                && !(_adjacency.Originals.Count == 1
                    && NarrowOriginal(_adjacency.Originals[0], policy));

            if (!_create)
            {
                var planned = GraphIndexOwnership
                    .For(_model)
                    .AdjacencyEntities
                    .Where(owned =>
                        owned.Definition == definition.Identity && owned.HasSnapshot)
                    .ToArray();

                if (planned.All(owned => !(owned.Role is GraphAdjacencyTableRole.Scope)))
                {
                    throw Conflict("Final adjacency capture requires its sealed schema-plan-owned table roles.");
                }

                // WHY: Another definition can add a shared canonical key during schema planning.
                // Final capture must consume the selected physical layout instead of choosing a new one.
                _compactNodes = planned.Any(owned => owned.Role is GraphAdjacencyTableRole.CompactNode);
                _compactOriginals = planned.Any(owned => owned.Role is GraphAdjacencyTableRole.CompactOriginal);

                if (_compactNodes)
                {
                    _anchor = null;
                    _reference = _nodeKey.Components;
                }
                else if (_adjacency.Declaration.CompactNodes
                    && _anchor is null)
                {
                    throw Conflict("The selected native endpoint anchor lost its qualified physical principal.");
                }
            }
        }

        /// <summary>Preserves the row-before-column-before-witness convention order.</summary>
        internal void Apply()
        {
            _adjacency.SelectReferences(_reference, _compactNodes, _compactOriginals);
            _adjacency.Tables.Clear();
            _adjacency.Columns.Clear();
            AddRows();
            var arc = AddOperationalColumns();
            AddNodeReferences(arc);
            AddOriginalReferences(arc);
        }

        /// <summary>Creates or captures the exact selected table roles and their common scope.</summary>
        private void AddRows()
        {
            List<GraphAdjacencyTableRole> roles =
            [
                GraphAdjacencyTableRole.Scope,
                GraphAdjacencyTableRole.Generation,
            ];

            if (_definition.IsMultigraph)
            {
                roles.Add(GraphAdjacencyTableRole.MultiOwner);
                roles.Add(GraphAdjacencyTableRole.MultiArc);
            }
            else
            {
                roles.Add(GraphAdjacencyTableRole.SimpleArc);
            }

            if (_compactNodes)
            {
                roles.Add(GraphAdjacencyTableRole.CompactNode);
            }

            if (_compactOriginals)
            {
                roles.Add(GraphAdjacencyTableRole.CompactOriginal);
            }

            // WHY: Use indexed traversal of the role list to apply model conventions in their stored order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var roleIndex = 0; roleIndex < roles.Count; roleIndex++)
            {
                var role = roles[roleIndex];

                var entity = Row(_model, _definition, role, _create);
                _adjacency.Tables.Add(role, entity);
                Scope(entity);

                if (role is not GraphAdjacencyTableRole.Scope)
                {
                    Operational(entity, "Generation", typeof(ulong));
                }
            }
        }
    }
}
