namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphPrivateProofSchema
{
    /// <summary>Interprets stored address coordinates without changing their canonical or physical origin.</summary>
    private readonly struct OriginContext
    {
        private readonly GraphModelDescriptor _definition;
        private readonly GraphSourceDescriptor? _owner;
        private readonly GraphKeyDescriptor? _template;
        private readonly bool _auxiliary;
        private readonly IReadOnlyList<IProperty> _locator;
        private readonly bool _simple;

        internal OriginContext(
            GraphModelDescriptor definition,
            GraphSourceDescriptor? owner,
            GraphKeyDescriptor? template,
            bool auxiliary,
            IReadOnlyList<IProperty> locator,
            bool simple
        )
        {
            _definition = definition;
            _owner = owner;
            _template = template;
            _auxiliary = auxiliary;
            _locator = locator;
            _simple = simple;
        }

        /// <summary>Captures every valid graph, owner and endpoint use of one stored coordinate.</summary>
        internal AddressCoordinate Origins(
            Coordinate<IProperty> coordinate,
            IProperty stored
        )
        {
            var uses = new List<AddressOrigin> { Origin(coordinate, stored) };
            var graphCoordinate = coordinate.Name.StartsWith("GraphAddress", StringComparison.Ordinal);

            if ((coordinate.Physical || graphCoordinate)
                && coordinate.Property is { } property
                && _owner is not null)
            {
                if ((_auxiliary && _locator.Contains(property))
                    || (graphCoordinate
                        && _owner.Key?.Properties.Any(candidate =>
                            ReferenceEquals(candidate.Metadata, property)) is true))
                {
                    uses.Add(new OwnerPropertyOrigin(stored, property));
                }

                if (_simple)
                {
                    foreach (var endpoint in new[] { _owner.SourceKey!, _owner.TargetKey! })
                    {
                        for (var index = 0; index < endpoint.DependentForeignKey.Count; index++)
                        {
                            if (ReferenceEquals(property, endpoint.DependentForeignKey[index].Metadata))
                            {
                                uses.Add(
                                    new ForeignKeyOrigin(
                                        stored,
                                        endpoint,
                                        property,
                                        endpoint.PrincipalKey[index].Metadata));
                            }
                        }

                        if (endpoint.BindingKind is GraphEndpointBindingKind.Direct)
                        {
                            // WHY: Visit canonical components by index and append every matching direct endpoint origin
                            // in stored order.
                            // ReSharper disable once ForCanBeConvertedToForeach
                            // ReSharper disable once LoopCanBeConvertedToQuery
                            for (var componentIndex = 0; componentIndex < endpoint.Components.Count; componentIndex++)
                            {
                                var component = endpoint.Components[componentIndex];

                                if (ReferenceEquals(component.Property?.Metadata, property))
                                {
                                    uses.Add(new EndpointOrigin(stored, endpoint, component));
                                }
                            }
                        }
                    }

                    if (ReferenceEquals(property, _owner.EdgeKind?.Metadata))
                    {
                        uses.Add(new EdgeKindOrigin(stored, property));
                    }
                }
            }

            return new AddressCoordinate(
                stored,
                Array.AsReadOnly(
                    uses
                        .Distinct()
                        // WHY: Keep this eager materialization explicit instead of using a spread.
                        // ReSharper disable once UseCollectionExpression
                        .ToArray()));
        }

        /// <summary>Resolves the exact primary canonical origin of one private address coordinate.</summary>
        internal AddressOrigin Origin(
            Coordinate<IProperty> coordinate,
            IProperty stored
        )
        {
            if (coordinate.Name.StartsWith("GraphAddress", StringComparison.Ordinal))
            {
                var originGraphKey = _definition.FixedInstanceKey is null
                    ? _template
                    : null;

                return new GraphOrigin(stored, originGraphKey, originGraphKey?.Components[coordinate.Index]);
            }

            if (_auxiliary)
            {
                return new OwnerPropertyOrigin(
                    stored,
                    coordinate.Property
                    ?? throw Invalid("An auxiliary private address lost its complete physical key origin."));
            }

            if (_simple && _owner is not null)
            {
                var endpointKey = coordinate.Slot switch
                {
                    2 => _owner.SourceKey,
                    3 => _owner.TargetKey,
                    _ => null,
                };

                var component = endpointKey is not null && coordinate.Index >= 0
                    ? endpointKey.Components[coordinate.Index]
                    : null;

                if (coordinate.Slot == 1
                    && _owner.Key is { } simpleKey
                    && coordinate.Index >= 0)
                {
                    var path = simpleKey.Components[coordinate.Index].Path;

                    if (path.Count > 0
                        && path[0] is nameof(SimpleEdgeKey<int>.First)
                            or nameof(SimpleEdgeKey<int>.Second))
                    {
                        endpointKey = path[0] == nameof(SimpleEdgeKey<int>.First)
                            ? _owner.SourceKey
                            : _owner.TargetKey;

                        component = endpointKey
                            ?.Components
                            .Single(candidate => candidate.Path.SequenceEqual(path.Skip(1)));
                    }
                }

                foreach (var endpoint in new[] { _owner.SourceKey!, _owner.TargetKey! })
                {
                    for (var index = 0; index < endpoint.DependentForeignKey.Count; index++)
                    {
                        if (ReferenceEquals(coordinate.Property, endpoint.DependentForeignKey[index].Metadata))
                        {
                            return new ForeignKeyOrigin(
                                stored,
                                endpoint,
                                endpoint.DependentForeignKey[index].Metadata,
                                endpoint.PrincipalKey[index].Metadata);
                        }
                    }
                }

                if (endpointKey is not null
                    && component is not null)
                {
                    return new EndpointOrigin(stored, endpointKey, component);
                }

                if (coordinate.Property is { } kind
                    && ReferenceEquals(kind, _owner.EdgeKind?.Metadata))
                {
                    return new EdgeKindOrigin(stored, kind);
                }

                if (coordinate.Literal is { } direction)
                {
                    return new LiteralOrigin(stored, direction);
                }

                throw Invalid("A simple private proof address lost its exact endpoint or direction origin.");
            }

            return coordinate.Literal is { } literal
                ? new LiteralOrigin(stored, literal)
                : new OwnerPropertyOrigin(
                    stored,
                    coordinate.Property
                    ?? throw Invalid("A private proof address lost its mapped owner origin."));
        }
    }
}
