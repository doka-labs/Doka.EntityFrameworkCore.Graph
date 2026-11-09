namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphAdjacencyModelConvention
{
    /// <summary>Applies one selected adjacency layout through ordered row, operational and witness phases.</summary>
    private readonly struct Application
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
                && !_nodeKey.Components.Any(component => component.Literal is not null)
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

                if (!planned.Any(owned => owned.Role is GraphAdjacencyTableRole.Scope))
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
            var roles = new List<GraphAdjacencyTableRole>
            {
                GraphAdjacencyTableRole.Scope,
                GraphAdjacencyTableRole.Generation,
            };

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

        /// <summary>Configures generation, online publication and arc operational columns.</summary>
        private IConventionEntityType AddOperationalColumns()
        {
            var header = _adjacency.Table(GraphAdjacencyTableRole.Scope);
            Operational(header, "NextGeneration", typeof(ulong));
            Operational(header, "ActiveGeneration", typeof(ulong?), true);
            Operational(header, "ActiveShape", typeof(byte[]), true);
            Operational(header, "ActiveProof", typeof(byte?), true);
            Operational(header, "TargetGeneration", typeof(ulong?), true);
            Operational(header, "TargetShape", typeof(byte[]), true);

            if (_adjacency.Declaration.OnlineRebuild)
            {
                Operational(header, "OnlineToken", typeof(byte[]), true);
                Operational(header, "OnlineGeneration", typeof(ulong?), true);
                Operational(header, "OnlinePreviousGeneration", typeof(ulong?), true);
                Operational(header, "OnlinePhase", typeof(byte?), true);
                Operational(header, "OnlineRevision", typeof(ulong?), true);
            }

            var generation = _adjacency.Table(GraphAdjacencyTableRole.Generation);
            Operational(generation, "ShapeFormat", typeof(int));
            Operational(generation, "ShapeDigest", typeof(byte[]));
            Operational(generation, "ShapeDocument", typeof(byte[]));
            Operational(generation, "CoverageValidated", typeof(byte));
            var arc = _adjacency.Table(
                _definition.IsMultigraph
                    ? GraphAdjacencyTableRole.MultiArc
                    : GraphAdjacencyTableRole.SimpleArc);

            Operational(arc, "Kind", typeof(byte));
            Operational(arc, "Orientation", typeof(byte));

            return arc;
        }

        /// <summary>Maps canonical endpoint references or their selected compact transport.</summary>
        private void AddNodeReferences(
            IConventionEntityType arc
        )
        {
            if (_compactNodes)
            {
                var map = _adjacency.Table(GraphAdjacencyTableRole.CompactNode);
                Operational(map, "Node", typeof(ulong), generated: true);
                CopyCanonical(map, "N", _nodeKey.Components);
                Operational(arc, "FromNode", typeof(ulong));
                Operational(arc, "ToNode", typeof(ulong));
                Endpoints(map, GraphAdjacencyEndpointSide.Node, "N");
            }
            else
            {
                CopyCanonical(arc, "F", _reference);
                CopyCanonical(arc, "T", _reference);
                Endpoints(arc, GraphAdjacencyEndpointSide.From, "F");
                Endpoints(arc, GraphAdjacencyEndpointSide.To, "T");
            }
        }

        /// <summary>Maps original identities and their actual physical witnesses.</summary>
        private void AddOriginalReferences(
            IConventionEntityType arc
        )
        {
            var originalOwner = _definition.IsMultigraph
                ? _adjacency.Table(GraphAdjacencyTableRole.MultiOwner)
                : arc;

            if (_definition.IsMultigraph)
            {
                var logical = (_adjacency.Originals.Count == 0
                        ? null
                        : _adjacency.Originals[0].Logical)
                    ?? throw Conflict("A multigraph adjacency requires its declared logical original source.");

                _ = logical;
                CopyCanonical(originalOwner, "L", _adjacency.Originals[0].LogicalComponents);
                CopyCanonical(arc, "L", _adjacency.Originals[0].LogicalComponents);
                Operational(originalOwner, "Kind", typeof(byte));
            }

            if (_compactOriginals)
            {
                var map = _adjacency.Table(GraphAdjacencyTableRole.CompactOriginal);
                Operational(map, "Original", typeof(ulong), generated: true);
                Operational(originalOwner, "Original", typeof(ulong));

                if (_definition.IsMultigraph)
                {
                    CopyCanonical(map, "L", _adjacency.Originals[0].LogicalComponents);
                }

                OriginalWitnesses(map);
            }
            else
            {
                OriginalWitnesses(originalOwner);
            }
        }

        /// <summary>Maps the existing graph scope or the explicit fixed-scope slot.</summary>
        private void Scope(
            IConventionEntityType entity
        )
        {
            if (_adjacency.Scope.Count == 0)
            {
                Operational(entity, "ScopeSlot", typeof(byte));
            }
            else
            {
                CopyCanonical(entity, "S", _adjacency.Scope);
            }
        }

        /// <summary>Copies every canonical component in its declared coordinate order.</summary>
        private void CopyCanonical(
            IConventionEntityType entity,
            string prefix,
            IReadOnlyList<GraphBoundKeyComponent> components
        )
        {
            // WHY: Use indexed traversal of the component list to apply model conventions in their stored order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var componentIndex = 0; componentIndex < components.Count; componentIndex++)
            {
                var component = components[componentIndex];

                var name = prefix + component.Index.ToString(CultureInfo.InvariantCulture);

                if (component.Property is { } property)
                {
                    Copy(entity, name, property, false);
                }
                else
                {
                    Operational(entity, name, component.ClrType);
                }
            }
        }

        /// <summary>Preserves qualified Host facets while binding one derived witness property.</summary>
        private IConventionProperty Copy(
            IConventionEntityType entity,
            string name,
            IConventionProperty source,
            bool nullable
        )
        {
            var type = nullable && source.ClrType.IsValueType && Nullable.GetUnderlyingType(source.ClrType) is null
                ? typeof(Nullable<>).MakeGenericType(source.ClrType)
                : source.ClrType;

            var property = Property(entity, name, type, nullable, _create);

            if (_create)
            {
                property.SetMaxLength(source.GetMaxLength());
                property.SetPrecision(source.GetPrecision());
                property.SetScale(source.GetScale());
                property.SetIsUnicode(source.IsUnicode());
                property.SetIsFixedLength(source.IsFixedLength());
                property.SetColumnType(
                    source.FindAnnotation(RelationalAnnotationNames.ColumnType)
                        ?.Value as string);

                property.SetCollation(source.GetCollation());
                property.SetValueConverter(source.GetValueConverter());
                property.SetProviderClrType(source.GetProviderClrType());

                foreach (var annotation in source
                    .GetAnnotations()
                    .Where(annotation =>
                        annotation.Name.Contains("CharSet", StringComparison.Ordinal)
                        || annotation.Name.Contains("CharacterSet", StringComparison.Ordinal)))
                {
                    property.SetAnnotation(annotation.Name, annotation.Value);
                }
            }

            _adjacency.Columns.Add(new GraphAdjacencyColumnBinding(property, source));

            return property;
        }

        /// <summary>Resets inherited Host conventions only for Graph operational storage.</summary>
        private IConventionProperty Operational(
            IConventionEntityType entity,
            string name,
            Type type,
            bool nullable = false,
            bool generated = false
        )
        {
            var property = Property(entity, name, type, nullable, _create);

            if (_create
                && property.FindAnnotation(GraphAdjacencyDescriptor.OperationalAnnotationName)
                        ?.Value
                    is not true)
            {
                var mutable = (IMutableProperty)property;
                mutable.SetValueConverter((ValueConverter?)null);
                mutable.SetValueConverter((Type?)null);
                mutable.SetProviderClrType(Nullable.GetUnderlyingType(type) ?? type);
                mutable.SetValueComparer((ValueComparer?)null);
                mutable.SetValueComparer((Type?)null);
                mutable.SetColumnType(null);
                mutable.SetCollation(null);
                mutable.SetIsFixedLength(null);
                mutable.SetMaxLength(null);
                mutable.SetPrecision(null);
                mutable.SetScale(null);
                mutable.SetIsUnicode(null);

                foreach (var annotation in property
                    .GetAnnotations()
                    .Where(annotation =>
                        annotation.Name.Contains("CharSet", StringComparison.Ordinal)
                        || annotation.Name.Contains("CharacterSet", StringComparison.Ordinal))
                    .ToArray())
                {
                    property.RemoveAnnotation(annotation.Name);
                }

                property.SetValueGenerated(
                    generated
                        ? ValueGenerated.OnAdd
                        : ValueGenerated.Never);

                property.SetAnnotation(GraphAdjacencyDescriptor.OperationalAnnotationName, true);
            }

            return property;
        }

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

                var witness = new List<IConventionProperty>();
                var selected = new List<IConventionProperty>();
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
                var witness = new List<IConventionProperty>();
                var selected = new List<IConventionProperty>();
                var equalities = new List<GraphAdjacencyColumnEquality>();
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
