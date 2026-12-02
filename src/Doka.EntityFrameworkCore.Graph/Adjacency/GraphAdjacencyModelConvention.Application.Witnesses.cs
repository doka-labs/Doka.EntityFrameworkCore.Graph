namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphAdjacencyModelConvention
{
    private readonly partial struct Application
    {
        /// <summary>Captures complete original-row witnesses and their canonical-coordinate equalities.</summary>
        private void OriginalWitnesses(
            IConventionEntityType entity
        )
        {
            var sparse = _adjacency.Originals.Count > 1;

            if (sparse)
            {
                Operational(entity, "Source", typeof(int));
            }

            // WHY: Use indexed traversal of the original list to apply model conventions in their stored order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var originalIndex = 0; originalIndex < _adjacency.Originals.Count; originalIndex++)
            {
                var original = _adjacency.Originals[originalIndex];

                List<IConventionProperty> witness = [];
                List<IConventionProperty> selected = [];
                original.Equalities.Clear();

                for (var component = 0; component < original.Principal.Count; component++)
                {
                    var source = original.Principal[component];
                    var scopeIndex = original
                            .Sources[0]
                            .GraphKey
                            ?.Components
                            .FirstOrDefault(innerComponent => innerComponent.Property == source)
                            ?.Index
                        ?? -1;

                    var logicalIndex = original.LogicalComponents
                            .FirstOrDefault(innerComponent => innerComponent.Property == source)
                            ?.Index
                        ?? -1;

                    var common = true switch
                    {
                        _ when scopeIndex >= 0 => _adjacency
                            .ScopeTuple(entity)[scopeIndex],
                        _ when logicalIndex >= 0 => entity.FindProperty(
                            "L"
                            + logicalIndex.ToString(CultureInfo.InvariantCulture)),
                        _ => null,
                    };

                    var property = !sparse && common is not null
                        ? common
                        : Copy(
                            entity,
                            "E"
                            + original.Slot.ToString(CultureInfo.InvariantCulture)
                            + "_"
                            + component.ToString(CultureInfo.InvariantCulture),
                            source,
                            sparse);

                    witness.Add(property);

                    if (sparse || common is null)
                    {
                        selected.Add(property);
                    }

                    if (common is not null
                        && common != property)
                    {
                        original.Equalities.Add(new GraphAdjacencyColumnEquality(common, property));
                    }
                }

                original.Witness = witness.AsReadOnly();
                original.Selected = selected.AsReadOnly();
            }
        }

        /// <summary>Captures each endpoint principal, selected witness and canonical-coordinate equality.</summary>
        private void Endpoints(
            IConventionEntityType entity,
            GraphAdjacencyEndpointSide side,
            string prefix
        )
        {
            var sparse = _adjacency.Endpoints.Count > 1;
            var local = side is GraphAdjacencyEndpointSide.Node
                ? _nodeKey.Components
                : _reference;

            var canonical = GraphBoundAdjacency.Properties(
                entity,
                Enumerable
                    .Range(0, local.Count)
                    .Select(index => prefix + index.ToString(CultureInfo.InvariantCulture)));

            // WHY: Use indexed traversal of the endpoint list to apply model conventions in their stored order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var endpointIndex = 0; endpointIndex < _adjacency.Endpoints.Count; endpointIndex++)
            {
                var endpoint = _adjacency.Endpoints[endpointIndex];

                endpoint.Uses.RemoveAll(use => use.Side == side);
                List<IConventionProperty> witness = [];
                List<IConventionProperty> selected = [];
                List<GraphAdjacencyColumnEquality> equalities = [];
                var principal = side is not GraphAdjacencyEndpointSide.Node
                    && _anchor is not null
                    && _adjacency.Declaration.CompactNodes
                    && !_compactNodes
                        ? GraphIndexPlanner.Tuple(endpoint.Scope, _anchor)
                        : endpoint.Principal;

                for (var component = 0; component < principal.Count; component++)
                {
                    var source = principal[component];
                    var scopeIndex = endpoint.Source.GraphKey?.Components
                            .FirstOrDefault(innerComponent => innerComponent.Property == source)
                            ?.Index
                        ?? -1;

                    var equalityIndex = side is not GraphAdjacencyEndpointSide.Node
                        && _anchor is not null
                        && _adjacency.Declaration.CompactNodes
                        && !_compactNodes
                            ? Position(_anchor, source)
                            : endpoint.Source.Key!.Components
                                .FirstOrDefault(innerComponent => innerComponent.Property == source)
                                ?.Index
                            ?? -1;

                    var common = true switch
                    {
                        _ when scopeIndex >= 0 => _adjacency
                            .ScopeTuple(entity)[scopeIndex],
                        _ when equalityIndex >= 0 => canonical[equalityIndex],
                        _ => null,
                    };

                    var property = !sparse && common is not null
                        ? common
                        : Copy(
                            entity,
                            side
                            + endpoint.Slot.ToString(CultureInfo.InvariantCulture)
                            + "_"
                            + component.ToString(CultureInfo.InvariantCulture),
                            source,
                            sparse);

                    witness.Add(property);

                    if (sparse || common is null)
                    {
                        selected.Add(property);
                    }

                    if (common is not null
                        && common != property)
                    {
                        equalities.Add(new GraphAdjacencyColumnEquality(common, property));
                    }
                }

                endpoint.Uses.Add(
                    new GraphBoundAdjacencyEndpointUse(
                        side,
                        entity,
                        witness.AsReadOnly(),
                        selected.AsReadOnly(),
                        canonical,
                        equalities.AsReadOnly(),
                        principal));
            }
        }
    }
}
