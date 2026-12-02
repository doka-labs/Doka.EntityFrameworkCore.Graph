namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphAdjacencyModelConvention
{
    private readonly partial struct Application
    {
        /// <summary>Configures generation, online publication and arc operational columns.</summary>
        private IConventionEntityType AddOperationalColumns()
        {
            var header = _adjacency.Table(GraphAdjacencyTableRole.Scope);
            Operational(header, "NextGeneration", typeof(ulong));
            Operational(header, "ActiveGeneration", typeof(ulong?), true);
            Operational(header, "ActiveShape", typeof(byte[]), true, fixedBytes: DigestBytes);
            Operational(header, "ActiveProof", typeof(byte?), true);
            Operational(header, "TargetGeneration", typeof(ulong?), true);
            Operational(header, "TargetShape", typeof(byte[]), true, fixedBytes: DigestBytes);

            if (_adjacency.Declaration.OnlineRebuild)
            {
                Operational(header, "OnlineToken", typeof(byte[]), true, fixedBytes: DigestBytes);
                Operational(header, "OnlineGeneration", typeof(ulong?), true);
                Operational(header, "OnlinePreviousGeneration", typeof(ulong?), true);
                Operational(header, "OnlinePhase", typeof(byte?), true);
                Operational(header, "OnlineRevision", typeof(ulong?), true);
            }

            var generation = _adjacency.Table(GraphAdjacencyTableRole.Generation);
            Operational(generation, "ShapeFormat", typeof(int));
            Operational(generation, "ShapeDigest", typeof(byte[]), fixedBytes: DigestBytes);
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

        // WHY: Shape digests are SHA-256 values and online tokens are 32 random bytes. A fixed width keeps them
        // indexable on every provider; SQL Server rejects an unbounded varbinary(max) as an index key column.
        // https://learn.microsoft.com/sql/t-sql/statements/create-index-transact-sql
        private const int DigestBytes = 32;

        /// <summary>Resets inherited Host conventions only for Graph operational storage.</summary>
        private IConventionProperty Operational(
            IConventionEntityType entity,
            string name,
            Type type,
            bool nullable = false,
            bool generated = false,
            int? fixedBytes = null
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
                mutable.SetIsFixedLength(
                    fixedBytes is null
                        ? null
                        : true);

                mutable.SetMaxLength(fixedBytes);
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
    }
}
