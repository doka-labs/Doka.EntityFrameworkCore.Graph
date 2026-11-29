namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Distinguishes local canonical components from canonical values reached through a host FK.</summary>
internal enum GraphEndpointBindingKind { Direct, PrincipalJoin }

/// <summary>Identifies the actual configured channel selected by EF's provider-side comparison.</summary>
internal enum GraphKeyComparisonChannel { Model, Provider }

/// <summary>Retains only a consumed graph-instance comparison declaration across EF runtime stripping.</summary>
internal sealed class GraphKeyComparisonDescriptor
{
    // WHY: This visitor has no operation state; sharing it avoids a visitor allocation per metadata comparison.
    private static readonly ReceiverUpcastRepresentation s_comparisonRepresentation = new();

    internal GraphKeyComparisonDescriptor(
        GraphKeyComparisonChannel channel,
        GraphPropertyDescriptor declaration,
        Type providerType,
        LambdaExpression equals,
        LambdaExpression hash
    )
    {
        if (channel is not (GraphKeyComparisonChannel.Model or GraphKeyComparisonChannel.Provider)
            || equals.ReturnType != typeof(bool)
            || equals.Parameters.Count != 2
            || equals.Parameters.Any(parameter => parameter.Type != providerType)
            || hash.ReturnType != typeof(int)
            || hash.Parameters.Count != 1
            || hash.Parameters[0].Type != providerType)
        {
            throw new GraphMappingException(
                GraphMappingFailureReason.InvalidManifest,
                "A selected provider comparison has an invalid channel or expression signature.");
        }

        GraphModelValidator.ValidateCapture(equals);
        GraphModelValidator.ValidateCapture(hash);
        Channel = channel;
        Declaration = declaration;
        ProviderType = providerType;
        EqualsExpression = equals;
        HashExpression = hash;
    }

    internal GraphKeyComparisonChannel Channel { get; }
    internal GraphPropertyDescriptor Declaration { get; }
    internal Type ProviderType { get; }
    internal LambdaExpression EqualsExpression { get; }
    internal LambdaExpression HashExpression { get; }

    /// <summary>Checks available declaration evidence and actual comparison facts without invoking callbacks.</summary>
    /// <remarks>
    /// Convention metadata proves the selected historical channel and nearest declaration. RuntimeProperty
    /// strips that history; only actual selected expressions, types, path and exact mapping-fallback facts
    /// remain verifiable. Honoring that selected assertion does not repair EF tracking/key comparison or
    /// recreate removed configuration evidence. An observationally identical historical override is unknown.
    /// A Provider declaration remains exact at its origin. Only intermediate RuntimeProperty mapping
    /// defaults can be resolved through that qualified origin; another actual custom Provider is a conflict.
    /// </remarks>
    internal void Validate(
        IProperty property
    ) => ResolveComparer(property);

    /// <summary>Resolves the actual selected Host assertion and verifies its retained typed expressions.</summary>
    internal ValueComparer ResolveComparer(
        IProperty property
    )
    {
        var comparer = ResolveComparer(Channel, Declaration.Metadata, property);

        if (comparer.Type != ProviderType
            || !SameExpression(EqualsExpression, comparer.EqualsExpression)
            || !SameExpression(HashExpression, comparer.HashCodeExpression))
        {
            throw new GraphMappingException(
                GraphMappingFailureReason.InvalidManifest,
                "The selected graph-instance comparison differs from its actual Host declaration.");
        }

        return comparer;
    }

    /// <summary>Owns selected-channel resolution for capture, validation and native comparison composition.</summary>
    internal static ValueComparer ResolveComparer(
        GraphKeyComparisonChannel channel,
        IProperty declaration,
        IProperty property
    )
    {
        var comparer = channel switch
        {
            GraphKeyComparisonChannel.Model => declaration.GetValueComparer(),
            GraphKeyComparisonChannel.Provider => declaration.GetProviderValueComparer(),
            _ => throw new GraphMappingException(
                GraphMappingFailureReason.InvalidManifest,
                "The selected graph-instance comparison channel is unknown."),
        };

        var providerType = EffectiveProviderType(declaration);

        if (property is IConventionProperty convention)
        {
            var selected = SelectDeclaration(convention);

            if (selected is null
                || selected.Value.Channel != channel
                || !ReferenceEquals(selected.Value.Property, declaration))
            {
                throw new GraphMappingException(
                    GraphMappingFailureReason.InvalidManifest,
                    "The retained comparison channel or origin is not EF's actual selected declaration.");
            }
        }

        GraphModelValidator.ValidateCapture(comparer.EqualsExpression);
        GraphModelValidator.ValidateCapture(comparer.HashCodeExpression);
        var visited = new HashSet<IReadOnlyProperty>(ReferenceEqualityComparer.Instance);

        for (var current = property; current is not null && visited.Add(current);)
        {
            var effective = current.GetProviderValueComparer();
            var fallback = (channel is GraphKeyComparisonChannel.Model || !ReferenceEquals(current, declaration))
                && IsRuntimeMappingFallback(current, effective);

            if (EffectiveProviderType(current) != providerType
                || (Nullable.GetUnderlyingType(comparer.Type) ?? comparer.Type) != providerType
                || (channel is GraphKeyComparisonChannel.Model
                    && (Nullable.GetUnderlyingType(current.ClrType) ?? current.ClrType) != providerType)
                || (!SameComparison(effective, comparer) && !fallback)
                || (channel is GraphKeyComparisonChannel.Model
                    && !SameComparison(current.GetValueComparer(), comparer)
                    && !(fallback
                        && SameComparison(
                            current.GetValueComparer(),
                            current.GetTypeMapping()
                                .Comparer))))
            {
                throw new GraphMappingException(
                    GraphMappingFailureReason.InvalidManifest,
                    "The selected graph-instance comparison conflicts with its actual EF key path.");
            }

            if (ReferenceEquals(current, declaration))
            {
                return comparer;
            }

            var principal = current.FindFirstPrincipal();

            if (ReferenceEquals(principal, current))
            {
                break;
            }

            current = principal;
        }

        throw new GraphMappingException(
            GraphMappingFailureReason.InvalidManifest,
            "The retained comparison declaration is not on EF's selected key path.");
    }

    private static bool SameComparison(
        ValueComparer first,
        ValueComparer second
    ) => first.Type == second.Type
        && SameExpression(first.EqualsExpression, second.EqualsExpression)
        && SameExpression(first.HashCodeExpression, second.HashCodeExpression);

    /// <summary>Compares proof representations without changing retained or executable comparer expressions.</summary>
    internal static bool SameExpression(
        LambdaExpression first,
        LambdaExpression second
    ) => ReferenceEquals(first, second)
        || ExpressionEqualityComparer.Instance.Equals(
            s_comparisonRepresentation.Visit(first),
            s_comparisonRepresentation.Visit(second));

    private static bool IsRuntimeMappingFallback(
        IProperty property,
        ValueComparer effective
    )
    {
        if (property.GetType() != typeof(RuntimeProperty))
        {
            return false;
        }

        // WHY: Generated setters do not preserve every inherited comparison in dependent getters.
        // The same-domain fallback is exactly key/mapping-key equality; a converted provider domain
        // instead uses mapping.ProviderValueComparer. A different custom override fails that proof,
        // and the caller never normalizes a Provider declaration's own actual comparer.
        return EffectiveProviderType(property) == (Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType)
            ? SameComparison(effective, property.GetKeyValueComparer())
            && SameComparison(
                effective,
                property.GetTypeMapping()
                    .KeyComparer)
            : SameComparison(
                effective,
                property.GetTypeMapping()
                    .ProviderValueComparer);
    }

    internal GraphKeyComparisonDescriptor Rebind(
        IModel model
    ) => new(Channel, Declaration.Rebind(model), ProviderType, EqualsExpression, HashExpression);

    internal static Type EffectiveProviderType(
        IReadOnlyProperty property
    )
    {
        // WHY: Explicit provider comparers can be available before convention-time type mapping.
        // Read the actual converter/provider configuration then; runtime FindTypeMapping resolves
        // its real lazy mapping. A comparer parameter type is never evidence of stored conversion.
        var provider = property.FindTypeMapping()
                ?.Converter?.ProviderClrType
            ?? property.GetValueConverter()
                ?.ProviderClrType
            ?? property.GetProviderClrType() ?? property.ClrType;

        return Nullable.GetUnderlyingType(provider) ?? provider;
    }

    /// <summary>Uses the same public EF declaration selector for capture and convention-time validation.</summary>
    internal static (GraphKeyComparisonChannel Channel, IConventionProperty Property)? SelectDeclaration(
        IConventionProperty property
    )
    {
        if (FindDeclaration(property, true) is { } provider)
        {
            return (GraphKeyComparisonChannel.Provider, provider);
        }

        if (EffectiveProviderType(property) == (Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType)
            && FindDeclaration(property, false) is { } model)
        {
            return (GraphKeyComparisonChannel.Model, model);
        }

        return null;

        static IConventionProperty? FindDeclaration(
            IConventionProperty start,
            bool providerChannel
        )
        {
            var visited = new HashSet<IConventionProperty>(ReferenceEqualityComparer.Instance);

            for (var current = start; current is not null && visited.Add(current);)
            {
                if ((providerChannel
                    ? current.GetProviderValueComparerConfigurationSource()
                    : current.GetValueComparerConfigurationSource()) is not null)
                {
                    return current;
                }

                // WHY: GetPrincipals enumerates other branches; EF selects only the first
                // principal and stops on self. Keep that selection in one shared authority.
                var principal = current.FindFirstPrincipal();

                if (ReferenceEquals(principal, current)
                    || (providerChannel
                        && principal is not null
                        && EffectiveProviderType(principal) != EffectiveProviderType(current)))
                {
                    return null;
                }

                current = principal;
            }

            return null;
        }
    }

    /// <summary>Makes only an implicit reference receiver upcast explicit for structural comparison.</summary>
    private sealed class ReceiverUpcastRepresentation : ExpressionVisitor
    {
        protected override Expression VisitMethodCall(
            MethodCallExpression node
        )
        {
            var visited = (MethodCallExpression)base.VisitMethodCall(node);

            if (visited is { Object: { } receiver, Method.DeclaringType: { } declaring }
                && receiver.Type != declaring
                && receiver.Type is { IsValueType: false, IsGenericParameter: false }
                && declaring.IsAssignableFrom(receiver.Type))
            {
                // WHY: C# emission can spell the same virtual call with its implicit reference
                // receiver upcast explicit. Keep method, arguments and all existing conversions;
                // boxing, downcasts and user conversions never qualify for removal or rewriting.
                return visited.Update(Expression.Convert(receiver, declaring), visited.Arguments);
            }

            return visited;
        }

        // WHY: Comparison proof must not reduce or reinterpret an opaque extension payload.
        protected override Expression VisitExtension(
            Expression node
        ) => node;
    }
}

/// <summary>Holds native components only while conventions may reconcile keys and foreign keys.</summary>
internal sealed record GraphBoundKey(
    Type CanonicalType,
    IReadOnlyList<IConventionProperty> Properties,
    IReadOnlyList<IReadOnlyList<string>> CanonicalPaths,
    GraphSelection? Selection = null,
    IConventionNavigation? Navigation = null,
    IConventionEntityType? PrincipalEntityType = null,
    LambdaExpression? Read = null,
    LambdaExpression? Split = null,
    LambdaExpression? Compose = null,
    GraphEndpointBindingKind BindingKind = GraphEndpointBindingKind.Direct,
    IReadOnlyList<IConventionProperty>? DependentForeignKey = null,
    IReadOnlyList<IConventionProperty>? PrincipalKey = null,
    IReadOnlyList<IConventionProperty>? CanonicalPrincipalKey = null,
    GraphBoundSource? PrincipalSource = null,

    // WHY: The compiler supplies these components, and the Components initializer below consumes them.
    // ReSharper disable once NotAccessedPositionalProperty.Global
    IReadOnlyList<GraphBoundKeyComponent>? CanonicalComponents = null
)
{
    internal IReadOnlyList<GraphBoundKeyComponent> Components { get; } = CanonicalComponents
        ?? Array.AsReadOnly(
            Properties
                .Select((property, index) => new GraphBoundKeyComponent(
                    index,
                    CanonicalPaths[index],
                    property.ClrType,
                    property,
                    null))

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray());
}

/// <summary>Preserves canonical order separately from the subset of real native source columns.</summary>
internal sealed record GraphBoundKeyComponent(
    int Index,
    IReadOnlyList<string> Path,
    Type ClrType,
    IConventionProperty? Property,
    GraphConstantValue? Literal
)
{
    internal GraphNativeValueFacts? NativeValue { get; set; }
}

/// <summary>Owns one mapped or immutable virtual coordinate, never a fabricated source property.</summary>
internal sealed class GraphKeyComponentDescriptor
{
    internal GraphKeyComponentDescriptor(
        int index,
        IReadOnlyList<string> path,
        Type clrType,
        GraphPropertyDescriptor? property,
        GraphConstantValue? literal,
        GraphNativeValueFacts? nativeValue = null,
        GraphKeyComparisonDescriptor? comparison = null
    )
    {
        if (property is null == literal is null
            || index < 0
            || (property is not null && property.ClrType != clrType)
            || (literal is not null && (literal.ValueType != clrType || literal.Value is null))
            || (comparison is not null && property is null))
        {
            throw new GraphMappingException(
                GraphMappingFailureReason.InvalidManifest,
                "A canonical component requires exactly one correctly typed mapped property or literal.");
        }

        Index = index;

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        Path = Array.AsReadOnly(path.ToArray());
        ClrType = clrType;
        Property = property;
        Literal = literal;
        NativeValue = nativeValue;
        Comparison = comparison;
        comparison?.Validate(property!.Metadata);
    }

    internal int Index { get; }
    internal IReadOnlyList<string> Path { get; }
    internal Type ClrType { get; }
    internal GraphPropertyDescriptor? Property { get; }
    internal GraphConstantValue? Literal { get; }
    internal GraphNativeValueFacts? NativeValue { get; }
    internal GraphKeyComparisonDescriptor? Comparison { get; }

    internal ValueConverter? Converter => Property?.Metadata.GetTypeMapping()
            .Converter
        ?? NativeValue?.Converter;

    internal RelationalTypeMapping? NativeMapping => Property?.Metadata.GetRelationalTypeMapping()
        ?? NativeValue?.Mapping;

    internal GraphKeyComponentDescriptor Rebind(
        IModel model
    )
    {
        var property = Property?.Rebind(model);

        return new GraphKeyComponentDescriptor(
            Index,
            Path,
            ClrType,
            property,
            Literal,
            NativeValue,
            Comparison?.Rebind(model));
    }
}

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
                    .Select((property, index) =>
                        new GraphKeyComponentDescriptor(index, CanonicalPaths[index], property.ClrType, property, null))

                    // WHY: Keep this eager materialization explicit instead of using a spread.
                    // ReSharper disable once UseCollectionExpression
                    .ToArray()).ToArray());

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
