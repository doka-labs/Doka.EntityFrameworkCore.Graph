namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Publishes and lazily reconstructs bindings once for each actual EF model.</summary>
internal static class GraphModelMapping
{
    private static readonly ConditionalWeakTable<IModel, ModelMappings> s_models = new();
    private static readonly ConditionalWeakTable<IModel, GraphPendingModelBindings> s_pendingModels = new();

    internal static void Stage(
        IModel model,
        GraphPendingModelBindings pending
    )
    {
        // WHY: EF migration generation writes a Type annotation as typeof without importing its namespace, so a
        // snapshot can fail to build or bind a same-name host type. Publish the closed inventory as count plus
        // canonical ordinal type tokens, which name their assembly and generate as plain string literals.
        var mutable = (IMutableModel)model;
        var previous = model
            .GetAnnotations()
            .Where(annotation => annotation.Name.StartsWith(
                    GraphCompiledModelBindings.AccessTypesAnnotationName + ":",
                    StringComparison.Ordinal)
                || annotation.Name.StartsWith(
                    GraphCompiledModelBindings.HostReadProofInventoryAnnotationName + ":",
                    StringComparison.Ordinal))
            .Select(annotation => annotation.Name)
            .ToArray();

        foreach (var name in previous)
        {
            mutable.RemoveAnnotation(name);
        }

        mutable.SetAnnotation(GraphCompiledModelBindings.AccessTypesAnnotationName, pending.Descriptors.Count);

        for (var index = 0; index < pending.Descriptors.Count; index++)
        {
            mutable.SetAnnotation(
                GraphCompiledModelBindings.AccessTypeAnnotationName(index),
                GraphCompiledModelBindings.TypeToken(pending.Descriptors[index].AccessType));

            if (pending.Descriptors[index].HostReadProofs.Count > 0)
            {
                // WHY: A separate scalar on the existing access inventory detects a dropped whole
                // coverage record before a generated model can publish a downgraded reverse index.
                mutable.SetAnnotation(
                    GraphCompiledModelBindings.HostReadProofInventoryItemName(index),
                    JsonSerializer.Serialize(
                        pending
                            .Descriptors[index]
                            .HostReadProofs
                            .Select(proof => proof.Name)
                            .Order(StringComparer.Ordinal)
                            .ToArray()));
            }
        }

        s_pendingModels.Remove(model);
        GraphNodeIndexModelAnnotations.Stage(mutable, pending.Descriptors);
        s_pendingModels.Add(model, pending);
    }

    internal static GraphPendingModelBindings? TakePending(
        IModel model
    )
    {
        if (!s_pendingModels.TryGetValue(model, out var pending))
        {
            return null;
        }

        s_pendingModels.Remove(model);

        return pending;
    }

    internal static GraphModelDescriptor Get(
        IModel model,
        Type accessType
    )
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(accessType);

        return s_models
            .GetValue(model, static actual => new ModelMappings(actual))
            .Resolve(model, accessType);
    }

    /// <summary>Gets one immutable selected-proof footprint without binding a typed graph or a context.</summary>
    internal static GraphHostProofModelIndex GetHostProofIndex(
        IModel model
    )
    {
        ArgumentNullException.ThrowIfNull(model);

        return s_models.GetValue(model, static actual => new ModelMappings(actual))
            .HostProofIndex;
    }

    /// <summary>Gets a model-derived feature footprint only for explicit controlled Host saves.</summary>
    internal static GraphHostProofModelIndex GetHostSaveIndex(
        IModel model
    )
    {
        ArgumentNullException.ThrowIfNull(model);

        return s_models.GetValue(model, static actual => new ModelMappings(actual))
            .HostSaveIndex;
    }

    internal static void Publish(
        IModel model,
        IReadOnlyList<GraphModelDescriptor> descriptors
    ) => s_models
        .GetValue(model, static actual => new ModelMappings(actual))
        .Publish(descriptors);

    /// <summary>Initializes each access binding once without serializing other bindings or warm reads.</summary>
    private sealed class ModelMappings
    {
        private readonly ConcurrentDictionary<Type, Lazy<GraphModelDescriptor>>
            _descriptors = new();

        private readonly Lazy<GraphHostProofModelIndex> _hostProofIndex;
        private readonly Lazy<GraphHostProofModelIndex> _hostSaveIndex;
        private IReadOnlyList<GraphModelDescriptor>? _published;

        internal ModelMappings(
            IModel model
        )
        {
            _hostProofIndex = new Lazy<GraphHostProofModelIndex>(
                () =>
                    GraphHostProofModelIndex.Create(Descriptors(model)),
                LazyThreadSafetyMode.ExecutionAndPublication);

            _hostSaveIndex = new Lazy<GraphHostProofModelIndex>(
                () =>
                    HostProofIndex.WithFeatureCapture(Descriptors(model)),
                LazyThreadSafetyMode.ExecutionAndPublication);
        }

        internal GraphHostProofModelIndex HostProofIndex => _hostProofIndex.Value;
        internal GraphHostProofModelIndex HostSaveIndex => _hostSaveIndex.Value;

        private IReadOnlyList<GraphModelDescriptor> Descriptors(
            IModel model
        )
        {
            var descriptors = Volatile.Read(ref _published);

            if (descriptors is not null)
            {
                return descriptors;
            }

            var types = GraphCompiledModelBindings.ReadAccessTypes(model);
            var restored = new GraphModelDescriptor[types.Count];

            for (var index = 0; index < restored.Length; index++)
            {
                // WHY: The typed lazy never requests either reverse index, preserving one actual model authority.
                restored[index] = Resolve(model, types[index]);
            }

            return restored;
        }

        internal GraphModelDescriptor Resolve(
            IModel model,
            Type accessType
        )
        {
            // WHY: Generated models have no convention-time binding. Only the winning lazy
            // reconstructs this access type; unrelated access types initialize independently.
            var binding = _descriptors.GetOrAdd(
                accessType,
                static (type, actualModel) =>
                    new Lazy<GraphModelDescriptor>(
                        () => GraphCompiledModelBindings.Read(actualModel, type),
                        LazyThreadSafetyMode.ExecutionAndPublication),
                model);

            try
            {
                return binding.Value;
            }
            catch
            {
                _descriptors.TryRemove(new KeyValuePair<Type, Lazy<GraphModelDescriptor>>(accessType, binding));

                throw;
            }
        }

        internal void Publish(
            IReadOnlyList<GraphModelDescriptor> descriptors
        )
        {
            var complete = new GraphModelDescriptor[descriptors.Count];

            for (var index = 0; index < descriptors.Count; index++)
            {
                var descriptor = descriptors[index];
                var published = new Lazy<GraphModelDescriptor>(descriptor);

                while (true)
                {
                    var binding = _descriptors.GetOrAdd(descriptor.AccessType, published);
                    GraphModelDescriptor existing;

                    try
                    {
                        existing = binding.Value;
                    }
                    catch
                    {
                        _descriptors.TryRemove(
                            new KeyValuePair<Type, Lazy<GraphModelDescriptor>>(
                                descriptor.AccessType,
                                binding));

                        continue;
                    }

                    if (existing.Identity != descriptor.Identity
                        || existing.GraphKeyType != descriptor.GraphKeyType
                        || existing.NodeKeyType != descriptor.NodeKeyType
                        || existing.EdgeKeyType != descriptor.EdgeKeyType
                        || existing.StorageShape != descriptor.StorageShape)
                    {
                        throw new GraphMappingException(
                            "Conflicting graph bindings were published for the same actual model.");
                    }

                    complete[index] = existing;

                    break;
                }
            }

            // WHY: Publish only the complete immutable population. Concurrent index/typed
            // requests still join the same per-access lazies instead of observing a partial list.
            Interlocked.CompareExchange(ref _published, Array.AsReadOnly(complete), null);
        }
    }
}
