namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphModelValidator
{
    /// <summary>Checks canonical identity and native nullability without allocating a projected tuple.</summary>
    /// <remarks>The caller selects the dependent native tuple for a principal-join binding.</remarks>
    internal static CanonicalKeyIssue InspectCanonicalKey<TProperty>(
        Type canonicalType,
        Type expectedType,
        int componentCount,
        IReadOnlyList<TProperty> native,
        Func<TProperty, bool> isNullable
    )
    {
        if (canonicalType != expectedType
            || componentCount == 0
            || native.Count == 0)
        {
            return CanonicalKeyIssue.Shape;
        }

        // WHY: Inspect native coordinates by index and report the first nullable coordinate before accepting the key.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < native.Count; index++)
        {
            if (isNullable(native[index]))
            {
                return CanonicalKeyIssue.NullableNativeComponent;
            }
        }

        return CanonicalKeyIssue.None;
    }

    internal static (Type GraphKey, Type NodeKey, Type EdgeKey) AccessKeys(
        Type accessType
    )
    {
        for (var type = accessType; type is not null; type = type.BaseType)
        {
            if (type.IsGenericType
                && type.GetGenericTypeDefinition() == typeof(GraphAccess<,,>))
            {
                var arguments = type.GetGenericArguments();

                return (arguments[0], arguments[1], arguments[2]);
            }
        }

        throw new GraphMappingException(
            GraphMappingFailureReason.CanonicalKeyTypeMismatch,
            "The declared access must specify its graph, node, and edge canonical key types.");
    }

    /// <summary>Checks core simple-edge coordinates without assuming component order or column names.</summary>
    private static void ValidateOwnerKeyLayout(
        GraphBoundKey? key
    )
    {
        if (key is null
            || !key.CanonicalType.IsGenericType
            || key.CanonicalType.GetGenericTypeDefinition() != typeof(SimpleEdgeKey<>))
        {
            return;
        }

        if (key.CanonicalPaths.Count != key.Components.Count)
        {
            throw new GraphMappingException("The canonical owner component layout is incomplete.");
        }

        if (key.CanonicalPaths is [{ Count: 0 }])
        {
            return;
        }

        const string first = nameof(SimpleEdgeKey<>.First);
        const string second = nameof(SimpleEdgeKey<>.Second);
        const string kind = nameof(SimpleEdgeKey<>.Kind);

        if (key.CanonicalPaths.Count(path => path is [kind]) != 1
            || key.CanonicalPaths.All(path => !(path.Count > 0 && path[0] == first))
            || key.CanonicalPaths.All(path => !(path.Count > 0 && path[0] == second))
            || key.CanonicalPaths.Any(path => path.Count == 0
                || (path[0] != first && path[0] != second && path is not [kind])))
        {
            throw new GraphMappingException(
                "A simple edge owner requires declared First, Second, and one root Kind component.");
        }
    }

    private static void Key(
        GraphBoundKey? key,
        Type expected,
        string role
    )
    {
        if (key is null)
        {
            throw new GraphMappingException($"The {role} role is required.");
        }

        var native = key.BindingKind is GraphEndpointBindingKind.PrincipalJoin
            ? key.DependentForeignKey ?? []
            : key.Properties;

        switch (InspectCanonicalKey(
            key.CanonicalType,
            expected,
            key.Components.Count,
            native,
            static property => property.IsNullable))
        {
            case CanonicalKeyIssue.None:
                // WHY: A valid canonical tuple still needs the selection-coercion check below.
                break;
            case CanonicalKeyIssue.Shape:
                Canonical($"The {role} role differs from its canonical access-key type.");
                break;
            case CanonicalKeyIssue.NullableNativeComponent:
                Canonical($"The {role} role cannot contain a nullable native component.");
                break;
            default:
                // WHY: InspectCanonicalKey owns this closed outcome set; new outcomes need an explicit mapping rule.
                throw new InvalidOperationException("Canonical key inspection returned an unknown outcome.");
        }

        if (key.Selection is GraphPropertySelection selection
            && (key.Properties.Count != 1 || key.Properties[0].ClrType != selection.ValueType))
        {
            Canonical($"The {role} role must use the actual mapped CLR type without a coercion.");
        }
    }

    [DoesNotReturn]
    private static void Canonical(
        string message
    ) => throw new GraphMappingException(GraphMappingFailureReason.CanonicalKeyTypeMismatch, message);

    /// <summary>Identifies the shared canonical tuple rule without prescribing frontend error wording.</summary>
    internal enum CanonicalKeyIssue
    {
        /// <summary>The canonical type and complete native tuple satisfy the shared rules.</summary>
        None,

        /// <summary>The canonical type differs or the component/native tuple is empty.</summary>
        Shape,

        /// <summary>A component of the native identity tuple permits null.</summary>
        NullableNativeComponent,
    }
}
