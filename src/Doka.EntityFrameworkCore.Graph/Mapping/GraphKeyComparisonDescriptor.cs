namespace Doka.EntityFrameworkCore.Graph;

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
