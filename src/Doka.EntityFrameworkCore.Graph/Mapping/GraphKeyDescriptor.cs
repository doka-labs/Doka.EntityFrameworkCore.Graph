namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Preserves canonical construction and ordered native components without an identity surrogate.</summary>
internal sealed class GraphKeyDescriptor
{
    internal GraphKeyDescriptor(
        Type canonicalType,
        IReadOnlyList<GraphPropertyDescriptor> properties,
        LambdaExpression? read,
        LambdaExpression? split,
        LambdaExpression? compose,
        string? navigationName = null,
        string? principalEntityName = null,
        GraphEndpointBindingKind bindingKind = GraphEndpointBindingKind.Direct,
        IReadOnlyList<GraphPropertyDescriptor>? dependentForeignKey = null,
        IReadOnlyList<GraphPropertyDescriptor>? principalKey = null,
        IReadOnlyList<GraphPropertyDescriptor>? canonicalPrincipalKey = null,
        string? principalSourcePath = null,
        IReadOnlyList<IReadOnlyList<string>>? canonicalPaths = null,
        IReadOnlyList<GraphKeyComponentDescriptor>? components = null
    )
    {
        CanonicalType = canonicalType;

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        Properties = Array.AsReadOnly(properties.ToArray());
        Read = read;
        Split = split;
        Compose = compose;
        NavigationName = navigationName;
        PrincipalEntityName = principalEntityName;
        BindingKind = bindingKind;
        DependentForeignKey = Array.AsReadOnly(dependentForeignKey?.ToArray() ?? []);
        PrincipalKey = Array.AsReadOnly(principalKey?.ToArray() ?? []);
        CanonicalPrincipalKey = Array.AsReadOnly(canonicalPrincipalKey?.ToArray() ?? []);
        PrincipalSourcePath = principalSourcePath;
        CanonicalPaths = Array.AsReadOnly(
            (canonicalPaths ?? [])

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .Select(path => (IReadOnlyList<string>)Array.AsReadOnly(path.ToArray()))

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray());

        var canonicalProperties = bindingKind is GraphEndpointBindingKind.PrincipalJoin
            ? CanonicalPrincipalKey
            : Properties;

        Components = Array.AsReadOnly(
            (components
                ?? canonicalProperties
                    .Select((property, index) => new GraphKeyComponentDescriptor(
                        index,
                        CanonicalPaths[index],
                        property.ClrType,
                        property,
                        null))

                    // WHY: Keep this eager materialization explicit instead of using a spread.
                    // ReSharper disable once UseCollectionExpression
                    .ToArray()).ToArray());

        ValidateComponents(canonicalType, read, bindingKind);
    }

    internal Type CanonicalType { get; }
    internal IReadOnlyList<GraphPropertyDescriptor> Properties { get; }
    internal LambdaExpression? Read { get; }
    internal LambdaExpression? Split { get; }
    internal LambdaExpression? Compose { get; }
    internal string? NavigationName { get; }
    internal string? PrincipalEntityName { get; }
    internal GraphEndpointBindingKind BindingKind { get; }
    internal IReadOnlyList<GraphPropertyDescriptor> DependentForeignKey { get; }
    internal IReadOnlyList<GraphPropertyDescriptor> PrincipalKey { get; }
    internal IReadOnlyList<GraphPropertyDescriptor> CanonicalPrincipalKey { get; }
    internal string? PrincipalSourcePath { get; }
    internal IReadOnlyList<IReadOnlyList<string>> CanonicalPaths { get; }
    internal IReadOnlyList<GraphKeyComponentDescriptor> Components { get; }

    private void ValidateComponents(
        Type canonicalType,
        LambdaExpression? read,
        GraphEndpointBindingKind bindingKind
    )
    {
        if (Components.Count != CanonicalPaths.Count
            || Components
                .Where((component, index) => component.Index != index
                    || !component.Path.SequenceEqual(CanonicalPaths[index]))
                .Any())
        {
            throw new GraphMappingException(
                GraphMappingFailureReason.InvalidManifest,
                "Canonical coordinates must preserve their complete declared order and paths.");
        }

        var mapped = Components
            .Where(component => component.Property is not null)
            .Select(component => component.Property!.Metadata);

        var expectedMapped = bindingKind is GraphEndpointBindingKind.PrincipalJoin
            ? CanonicalPrincipalKey
            : Properties;

        if (!mapped.SequenceEqual(expectedMapped.Select(property => property.Metadata)))
        {
            throw new GraphMappingException(
                GraphMappingFailureReason.InvalidManifest,
                "Canonical mapped coordinates differ from their actual physical binding subset.");
        }

        // WHY: Use indexed traversal of the component list to validate and capture the supplied coordinate lists in
        // their existing order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var componentIndex = 0; componentIndex < Components.Count; componentIndex++)
        {
            var component = Components[componentIndex];

            var parameter = Expression.Parameter(canonicalType, "canonical");

            if (GraphKeyExpressionShape.ReadComponent(parameter, component.Path)
                    .Type
                != component.ClrType)
            {
                throw new GraphMappingException(
                    GraphMappingFailureReason.InvalidManifest,
                    "A canonical coordinate differs from its declared member type.");
            }

            if (component.Literal is { } literal
                && (read is null
                    || GraphKeyExpressionShape.ReadComponent(read.Body, component.Path) is not ConstantExpression
                        constant
                    || constant.Type != literal.ValueType
                    || !Equals(constant.Value, literal.Value)))
            {
                throw new GraphMappingException(
                    GraphMappingFailureReason.InvalidManifest,
                    "A virtual coordinate differs from its declared source read expression.");
            }
        }
    }

    internal GraphKeyDescriptor Rebind(
        IModel model
    ) => new(
        CanonicalType,
        Properties
            .Select(property => property.Rebind(model))
            .ToArray(),
        Read,
        Split,
        Compose,
        NavigationName,
        PrincipalEntityName,
        BindingKind,
        DependentForeignKey
            .Select(property => property.Rebind(model))
            .ToArray(),
        PrincipalKey
            .Select(property => property.Rebind(model))
            .ToArray(),
        CanonicalPrincipalKey
            .Select(property => property.Rebind(model))
            .ToArray(),
        PrincipalSourcePath,
        CanonicalPaths,
        Components
            .Select(component => component.Rebind(model))
            .ToArray());
}
