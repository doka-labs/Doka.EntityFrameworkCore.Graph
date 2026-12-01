namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphModelCompiler
{
    /// <summary>Groups explicit node-source declarations without changing ordinary source participation.</summary>
    private static IReadOnlyList<GraphBoundNodeIndex> BindNodeIndexes(
        GraphBoundDefinition definition
    )
    {
        if (definition.Sources.All(source => source.Declaration.Node?.Indexes is not { Count: > 0 }))
        {
            return Array.Empty<GraphBoundNodeIndex>();
        }

        var grouped = new SortedDictionary<string, List<GraphBoundNodeIndexSource>>(StringComparer.Ordinal);

        foreach (var source in definition.Sources)
        {
            if (source.Declaration.Node?.Indexes is not { } declarations)
            {
                continue;
            }

            // WHY: Preserve each declaration's axis order while grouping independently mapped sources.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < declarations.Count; index++)
            {
                var declaration = declarations[index];
                ValidateNodeIndexDeclaration(declaration);
                var (key, inputs) = BindNodeIndexInputs(source, declaration);

                if (!grouped.TryGetValue(declaration.Name, out var contributions))
                {
                    contributions = [];
                    grouped.Add(declaration.Name, contributions);
                }

                RequireCompatible(contributions, declaration);

                contributions.Add(
                    new GraphBoundNodeIndexSource(
                        source,
                        declaration,
                        key,

                        // WHY: Keep this eager materialization explicit instead of using a spread.
                        // ReSharper disable once UseCollectionExpression
                        Array.AsReadOnly(inputs.ToArray())));
            }
        }

        return Array.AsReadOnly(
            grouped
                .Values
                .Select(sources => new GraphBoundNodeIndex(sources[0].Declaration, sources.AsReadOnly()))

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray());
    }

    /// <summary>
    /// Adds the sort-key, coordinate and membership roles of one declaration and collects its inputs.
    /// </summary>
    private static (GraphBoundKey? Key, HashSet<IConventionProperty> Inputs) BindNodeIndexInputs(
        GraphBoundSource source,
        GraphNodeIndexDeclaration declaration
    )
    {
        var inputs = new HashSet<IConventionProperty>();
        var key = BindKey(source, declaration.SortKey);

        if (declaration.Kind is GraphNodeIndexKind.Ordered
            && (key is null || key.CanonicalType != declaration.SortKeyType))
        {
            throw new GraphMappingException("An ordered node index requires its complete mapped sort key.");
        }

        if (key is not null)
        {
            inputs.UnionWith(key.Properties);

            if (key.Properties.Any(property => property.IsNullable)
                && declaration.NullOrder is GraphNodeIndexNullOrder.Unspecified)
            {
                throw new GraphMappingException(
                    "Nullable node-index sort components require explicit null order.");
            }

            source.Roles.Add(
                new GraphBoundRole(
                    GraphRoleKind.NodeIndexSortKey,
                    key.Properties,
                    declaration.Name,
                    key.Read,
                    ValueType: declaration.SortKeyType,
                    KeyBinding: key));
        }

        // WHY: Axis ordinals are part of the declared geometric contract, not a property-name sort.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var axis = 0; axis < declaration.Coordinates.Count; axis++)
        {
            var coordinate = declaration.Coordinates[axis];
            var properties = IndexInputs(source, coordinate);
            inputs.UnionWith(properties);
            source.Roles.Add(
                new GraphBoundRole(
                    GraphRoleKind.NodeIndexCoordinate,
                    properties,
                    declaration.Name + ":" + axis.ToString(CultureInfo.InvariantCulture),
                    coordinate,
                    ValueType: typeof(double)));
        }

        if (declaration.Membership is { } membership)
        {
            var properties = IndexInputs(source, membership);
            inputs.UnionWith(properties);
            source.Roles.Add(
                new GraphBoundRole(
                    GraphRoleKind.NodeIndexMembership,
                    properties,
                    declaration.Name,
                    membership,
                    ValueType: typeof(bool)));
        }

        return (key, inputs);
    }

    private static void RequireCompatible(
        List<GraphBoundNodeIndexSource> contributions,
        GraphNodeIndexDeclaration declaration
    )
    {
        if (contributions.Count > 0)
        {
            var first = contributions[0].Declaration;

            if (first.Kind != declaration.Kind
                || first.Storage != declaration.Storage
                || first.Visibility != declaration.Visibility
                || first.SortKeyType != declaration.SortKeyType
                || first.Coordinates.Count != declaration.Coordinates.Count
                || first.Descending != declaration.Descending
                || first.NullOrder != declaration.NullOrder
                || first.TablePrefix != declaration.TablePrefix
                || first.Schema != declaration.Schema)
            {
                throw new GraphMappingException(
                    "Node sources declare incompatible contracts for one index name.");
            }
        }
    }

    /// <summary>Rejects implicit storage/visibility defaults before any private table is declared.</summary>
    private static void ValidateNodeIndexDeclaration(
        GraphNodeIndexDeclaration declaration
    )
    {
        if (declaration.Storage is null
            || declaration.Visibility is null)
        {
            throw new GraphMappingException("A node index requires explicit storage and visibility selections.");
        }

        if (declaration is { Kind: GraphNodeIndexKind.Kd, Coordinates.Count: 0 })
        {
            throw new GraphMappingException("A k-d index requires at least one explicitly mapped coordinate axis.");
        }

        if (declaration is { Storage: GraphNodeIndexStorage.Process, TablePrefix: not null })
        {
            throw new GraphMappingException("A process index cannot declare persistent index tables.");
        }
    }

    /// <summary>Uses the existing expression-input reader without compiling a client predicate.</summary>
    private static ReadOnlyCollection<IConventionProperty> IndexInputs(
        GraphBoundSource source,
        LambdaExpression expression
    )
    {
        GraphModelValidator.ValidateCapture(expression);
        var reader = new GraphExpressionProperties(source.EntityType, expression.Parameters[0]);
        reader.Visit(expression.Body);

        return Array.AsReadOnly(
            reader
                .Properties
                .Select(property => (IConventionProperty)property)

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray());
    }

    /// <summary>Freezes source references, native sort components, and property footprints together.</summary>
    private static IReadOnlyList<GraphNodeIndexDescriptor> CaptureNodeIndexes(
        GraphBoundDefinition definition,
        GraphProviderModelFacts? facts
    ) => definition.NodeIndexes.Count == 0
        ? Array.Empty<GraphNodeIndexDescriptor>()
        : Array.AsReadOnly(
            definition
                .NodeIndexes
                .Select(index => new GraphNodeIndexDescriptor(
                    index.Declaration.Name,
                    index.Declaration.Kind,
                    index.Declaration.Storage!.Value,
                    index.Declaration.Visibility!.Value,
                    index.Declaration.Coordinates.Count,
                    index.Declaration.SortKeyType,
                    index.Declaration.Descending,
                    index.Declaration.NullOrder,
                    Array.AsReadOnly(
                        index
                            .Sources
                            .Select(source => new GraphNodeIndexSourceDescriptor(
                                source.Source.Path,
                                source.Declaration.Membership,

                                // WHY: Keep this eager materialization explicit instead of using a spread.
                                // ReSharper disable once UseCollectionExpression
                                Array.AsReadOnly(source.Declaration.Coordinates.ToArray()),
                                CaptureKey(source.SortKey, facts),
                                Array.AsReadOnly(
                                    source
                                        .Properties
                                        .Select(property => CaptureProperty(property, facts))

                                        // WHY: Keep this eager materialization explicit instead of using a spread.
                                        // ReSharper disable once UseCollectionExpression
                                        .ToArray())))

                            // WHY: Keep this eager materialization explicit instead of using a spread.
                            // ReSharper disable once UseCollectionExpression
                            .ToArray()),
                    index.Tables,
                    index.RevisionOwner))

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray());
}
