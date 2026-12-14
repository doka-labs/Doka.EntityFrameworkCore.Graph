namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphCompiledModelBindings
{
    private sealed partial class ProfileReader
    {
        internal GraphModelDescriptor Definition(
            JsonElement value
        )
        {
            var (graphKeyType, nodeKeyType, edgeKeyType) = AccessKeys(value);

            _identity = Text(value[1]);
            var privateInstance = Proof(value[9]);
            CapturePrivateDeclarations(value, privateInstance);
            _native = Native(value[10]);
            _fixedInstance = Constant(value[8]);
            var sources = value[12]
                .EnumerateArray()
                .Select(Source)
                .ToArray();

            var imageJournal = value.GetArrayLength() == 20;
            var nodeIndexes = value.GetArrayLength() == 19 || (imageJournal && !IsNull(value[18]))
                ? NodeIndexes(value[18], sources)
                : [];

            RequireSourceOwnership(sources);

            var (timePolicy, timeConverter) = TimePolicy(value[11]);

            var coverage = Coverage(value[16], out var coverageShape, out var coverageChecks);
            GraphStorageShape? creationShape = null;
            IReadOnlyList<GraphStorageCheckFacts>? creationChecks = null;
            var privateStorage = privateInstance is not null || sources.Any(source => source.PrivateProofs is not null);
            privateStorage |= nodeIndexes.Any(index => index.Tables is not null || index.RevisionOwner is not null);
            var adjacency = Adjacency(value[15], sources);

            if (!IsNull(value[17]))
            {
                (creationShape, creationChecks) = Storage(value[17]);
            }

            ValidateCreationStorage(sources, privateStorage, creationShape, coverageShape);

            var descriptor = new GraphModelDescriptor(
                _accessType,
                Text(value[1]),
                new GraphRules(
                    EnumValue<GraphKind>(value[2]),
                    value[4]
                        .GetBoolean(),
                    value[3]
                        .GetBoolean()),
                graphKeyType,
                nodeKeyType,
                edgeKeyType,
                _fixedInstance is { Value: { } fixedKey }
                    ? GraphInstanceKey.FromTracked(graphKeyType, fixedKey)
                    : null,
                sources,
                privateInstance,
                _native,
                timePolicy,
                timeConverter,
                false,
                value[13]
                    .EnumerateArray()
                    .Select(EnumValue<GraphSchemaIntegrityObligation>)
                    .ToArray(),
                adjacency,
                coverage,
                creationShape ?? coverageShape,
                creationChecks
                ?? coverageChecks
                ?? (privateStorage
                    ? adjacency?.Checks
                    : null),
                nodeIndexes,
                imageJournal);

            if (creationShape is not null
                && descriptor.StorageShape != creationShape)
            {
                throw Invalid("Creation and adjacency cannot describe different native storage.");
            }

            ValidateDescriptor(descriptor);

            return descriptor;
        }

        private (Type GraphKey, Type NodeKey, Type EdgeKey) AccessKeys(
            JsonElement value
        )
        {
            var graphKeyType = Resolve(value[5]);
            var nodeKeyType = Resolve(value[6]);
            var edgeKeyType = Resolve(value[7]);
            var expected = GraphModelValidator.AccessKeys(_accessType);

            if (expected != (graphKeyType, nodeKeyType, edgeKeyType))
            {
                throw new GraphMappingException(
                    GraphMappingFailureReason.CanonicalKeyTypeMismatch,
                    "The generated graph key types differ from the caller-known access types.");
            }

            return (graphKeyType, nodeKeyType, edgeKeyType);
        }

        private static void RequireSourceOwnership(
            GraphSourceDescriptor[] sources
        )
        {
            var identities = sources
                .Select(source => source.Path)
                .ToHashSet(StringComparer.Ordinal);

            if (identities.Count != sources.Length
                || sources.Any(source => source.OwnerPath is { } owner
                    && !identities.Contains(owner)))
            {
                throw Invalid("The graph source ownership layout is incomplete or duplicated.");
            }
        }

        /// <summary>Reads only the explicit temporal conversion contract of the closed profile.</summary>
        private (GraphTimePolicy? Policy, LambdaExpression? Converter) TimePolicy(
            JsonElement value
        )
        {
            if (!IsNull(value))
            {
                RequireArray(value, 4);

                if (value[3]
                    .GetBoolean())
                {
                    throw new GraphMappingException(
                        GraphMappingFailureReason.CompiledProfileUnsupported,
                        "An opaque time converter requires ordinary model bindings.");
                }

                var timeConverter = Lambda(value[2]);
                var converter = (Func<DateTime, DateTime>?)timeConverter?.Compile();

                return (new GraphTimePolicy(
                    EnumValue<GraphTimePrecision>(value[0]),
                    EnumValue<GraphTimePrecisionLoss>(value[1]),
                    converter), timeConverter);
            }

            return (null, null);
        }

        /// <summary>Requires captured native storage for every profile feature that consumes it.</summary>
        private void ValidateCreationStorage(

            // WHY: Profile features that consume captured native storage require it.
            // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Local
            IReadOnlyList<GraphSourceDescriptor> sources,

            // WHY: Private proof storage only requires the captured creation storage shape.
            // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Local
            bool privateStorage,
            GraphStorageShape? creationShape,
            GraphStorageShape? coverageShape
        )
        {
            if (sources.Any(source => source.CreationProperties.Any(property =>
                    property.RequiresCapturedNativeStorage))
                && creationShape is null)
            {
                throw Invalid("Native creation facts require their complete captured storage document.");
            }

            if (privateStorage && creationShape is null)
            {
                throw Invalid(
                    "Private proof storage requires its captured native document and CHECK facts; "
                    + "regenerate the complete compiled model.");
            }

            if (new GraphWorksetDescriptor(_identity!, _model).LiteralCarriers.Any()
                && creationShape is null)
            {
                throw Invalid("Literal scalar carriers require their complete captured storage document.");
            }

            var installedPrefix = GraphWorksetDescriptor.Name(_identity!);

            if (_model
                    .GetEntityTypes()
                    .Any(entity => entity.Name == GraphWorksetDescriptor.ObservedOwnerName(installedPrefix)
                        || entity.Name.StartsWith(installedPrefix + ":Observed:", StringComparison.Ordinal))
                && creationShape is null)
            {
                throw Invalid("Installed observed storage requires its complete captured native document.");
            }

            if (coverageShape is not null
                && creationShape is not null
                && coverageShape != creationShape)
            {
                throw Invalid("Creation and host-read coverage cannot describe different native storage.");
            }
        }

        /// <summary>Validates the complete reconstructed descriptor before it becomes observable.</summary>
        private void ValidateDescriptor(
            GraphModelDescriptor descriptor
        )
        {
            var selectedProperties = GraphModelFactSelection.SelectedProperties(descriptor);

            // WHY: Use indexed traversal of the property list to validate the selected property footprint before
            // publishing the loaded descriptor.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var propertyIndex = 0; propertyIndex < selectedProperties.Count; propertyIndex++)
            {
                var property = selectedProperties[propertyIndex];

                GraphModelValidator.ValidateSelectedMapping(property, ((IProperty)property).GetTypeMapping());
            }

            ValidateLoaded(descriptor);
            ValidateLiteralAnchors(descriptor);
            ValidateNativeProperties(descriptor);
            descriptor.Workset.Validate(descriptor.Sources);
            descriptor.Workset.ValidateAddresses(descriptor);
            descriptor.Workset.ValidateInstalledObserved(descriptor);
            GraphManifestCodeGenerator.ValidateStorageShape(descriptor);
        }

        /// <summary>Retains declared private identities before source keys are reconstructed.</summary>
        private void CapturePrivateDeclarations(
            JsonElement definition,
            GraphPrivateProofDescriptor? instance
        )
        {
            if (instance is not null)
            {
                Add(null, instance);
            }

            foreach (var source in definition[12]
                .EnumerateArray())
            {
                RequireArray(source, 14);

                if (Proof(source[12]) is { } storage)
                {
                    Add(Text(source[0]), storage);
                }
            }

            return;

            void Add(
                string? path,
                GraphPrivateProofDescriptor storage
            )
            {
                var name = GraphConstraintReconciler.ProofEntityName(_identity!, path);

                if (!(_privateDeclarations ??= new Dictionary<string, PrivateAnchorDeclaration>(StringComparer.Ordinal))
                    .TryAdd(
                        name,
                        new PrivateAnchorDeclaration(path, storage)))
                {
                    throw Invalid("A private literal anchor declaration has a duplicate owner.");
                }
            }
        }

        /// <summary>Checks early native anchors against their exact original key after full binding.</summary>
        private void ValidateLiteralAnchors(
            GraphModelDescriptor descriptor
        )
        {
            if (_literalAnchorBindings is not { } pending)
            {
                return;
            }

            // WHY: Use indexed traversal of the source list to validate literal anchors in the frozen source and
            // component order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var sourceIndex = 0; sourceIndex < descriptor.Sources.Count; sourceIndex++)
            {
                var source = descriptor.Sources[sourceIndex];

                var keys = new[] { source.GraphKey, source.Key, source.SourceKey, source.TargetKey }
                    .Concat(source.Roles.Select(role => role.KeyBinding))
                    .OfType<GraphKeyDescriptor>();

                foreach (var key in keys)
                {
                    // WHY: Use indexed traversal of the component list to validate literal anchors in the frozen source
                    // and component order.
                    // ReSharper disable once ForCanBeConvertedToForeach
                    for (var componentIndex = 0; componentIndex < key.Components.Count; componentIndex++)
                    {
                        var component = key.Components[componentIndex];

                        if (!pending.Remove(component, out var anchor))
                        {
                            continue;
                        }

                        var carrier = anchor.DeclaringType.FindAnnotation(GraphWorksetDescriptor.AnnotationName)
                            ?.Value is true;

                        var expected = carrier
                            ? GraphWorksetDescriptor.LiteralAnchor(descriptor, key, component)
                            : GraphPrivateProofSchema.LiteralAnchor(descriptor, key, component);

                        if (!ReferenceEquals(expected, anchor))
                        {
                            throw Invalid(
                                carrier
                                    ? "A literal scalar carrier differs from its exact declared key coordinate."
                                    : "A private literal anchor differs from its exact declared address origin.");
                        }
                    }
                }
            }

            if (pending.Count != 0)
            {
                throw Invalid("A private literal anchor has no original declared canonical component.");
            }
        }
    }
}
