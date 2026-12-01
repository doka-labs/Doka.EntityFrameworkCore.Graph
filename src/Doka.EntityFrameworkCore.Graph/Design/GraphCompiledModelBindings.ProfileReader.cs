namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphCompiledModelBindings
{
    /// <summary>Builds expression metadata without arbitrary CLR activation or host callback invocation.</summary>
    private sealed partial class ProfileReader
    {
        private readonly Type _accessType;
        private readonly Dictionary<string, Type> _knownTypes;
        private readonly IModel _model;
        private readonly Dictionary<int, ParameterExpression> _parameters = [];
        private ValueComparer? _fixedComparer;
        private GraphConstantValue? _fixedInstance;
        private string? _identity;
        private Dictionary<GraphKeyComponentDescriptor, IProperty>? _literalAnchorBindings;
        private GraphProviderModelFacts? _native;
        private Dictionary<string, PrivateAnchorDeclaration>? _privateDeclarations;

        internal ProfileReader(
            IModel model,
            Type accessType
        )
        {
            _model = model;
            _accessType = accessType;
            _knownTypes = CreateKnownTypes(model, accessType);
        }

        private static void ValidateLoaded(
            GraphModelDescriptor descriptor
        )
        {
            if (!descriptor.IsMultigraph
                && descriptor.EdgeKeyType != typeof(SimpleEdgeKey<>).MakeGenericType(descriptor.NodeKeyType))
            {
                throw new GraphMappingException(
                    GraphMappingFailureReason.CanonicalKeyTypeMismatch,
                    "A simple generated graph has a different canonical edge identity.");
            }

            // WHY: Keep ordered index access to revalidate loaded sources in their stored order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var sourceIndex = 0; sourceIndex < descriptor.Sources.Count; sourceIndex++)
            {
                var source = descriptor.Sources[sourceIndex];

                var auxiliary = GraphSourceScope.IsAuxiliary(source.Kind);

                if (auxiliary)
                {
                    // WHY: Auxiliary scope can originate on an actual parent. Generated models
                    // validate that same complete owner chain instead of demanding a child column.
                    _ = GraphSourceScope.Resolve(descriptor, source);
                    _ = GraphSourceScope.OwnerRole(source);
                }

                if (descriptor.FixedInstanceKey is null
                    && (source.GraphKey is not null || !auxiliary))
                {
                    ValidateLoadedKey(descriptor, source, source.GraphKey, descriptor.GraphKeyType);
                }

                if (source.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode)
                {
                    ValidateLoadedKey(descriptor, source, source.Key, descriptor.NodeKeyType);
                }
                else if (source.Kind is GraphSourceKind.Edge)
                {
                    ValidateLoadedKey(descriptor, source, source.SourceKey, descriptor.NodeKeyType);
                    ValidateLoadedKey(descriptor, source, source.TargetKey, descriptor.NodeKeyType);

                    if (descriptor.IsMultigraph)
                    {
                        ValidateLoadedKey(descriptor, source, source.Key, descriptor.EdgeKeyType);
                    }
                }
            }
        }

        private static void ValidateLoadedKey(
            GraphModelDescriptor descriptor,
            GraphSourceDescriptor source,
            GraphKeyDescriptor? key,
            Type expected
        )
        {
            var native = key?.BindingKind is GraphEndpointBindingKind.PrincipalJoin
                ? key.DependentForeignKey
                : key?.Properties;

            if (key is null
                || native is null
                || key.Read?.ReturnType != expected
                || GraphModelValidator.InspectCanonicalKey(
                        key.CanonicalType,
                        expected,
                        key.Components.Count,
                        native,
                        static property => property.IsNullable)
                    is not GraphModelValidator.CanonicalKeyIssue.None)
            {
                throw new GraphMappingException(
                    GraphMappingFailureReason.CanonicalKeyTypeMismatch,
                    "The generated model omits a complete nonnullable canonical graph role.");
            }

            if (key.NavigationName is not null)
            {
                var navigation = source.Metadata.FindNavigation(key.NavigationName)
                    ?? throw Invalid("A generated endpoint navigation is missing.");

                if (key.DependentForeignKey.Count != key.PrincipalKey.Count
                    || key.CanonicalPrincipalKey.Count == 0
                    || !SameProperties(key.DependentForeignKey, navigation.ForeignKey.Properties)
                    || !SameProperties(key.PrincipalKey, navigation.ForeignKey.PrincipalKey.Properties)
                    || descriptor.Sources.All(candidate => !(candidate.Path == key.PrincipalSourcePath
                        && candidate.Metadata == navigation.TargetEntityType)))
                {
                    throw Invalid("The generated endpoint storage and canonical binding tuples differ.");
                }
            }
        }

        private static bool SameProperties(
            IReadOnlyList<GraphPropertyDescriptor> captured,
            IReadOnlyList<IProperty> actual
        ) => captured.Count == actual.Count
            && captured
                .Select(property => property.Metadata)
                .SequenceEqual(actual);
    }
}
