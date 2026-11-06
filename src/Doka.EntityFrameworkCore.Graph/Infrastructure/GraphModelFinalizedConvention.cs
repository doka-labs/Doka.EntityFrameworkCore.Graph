namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Transfers pending bindings only after the source model has become read-only.</summary>
internal sealed class GraphModelRuntimeBindingConvention : IModelFinalizedConvention
{
    public IModel ProcessModelFinalized(
        IModel model
    )
    {
        if (GraphModelMapping.TakePending(model) is not { } pending)
        {
            return model;
        }

        try
        {
            foreach (var property in pending.Descriptors.SelectMany(GraphModelFactSelection.SelectedProperties))
            {
                GraphModelValidator.ValidateSelectedMapping(property, ((IProperty)property).GetTypeMapping());
            }

            GraphModelBindingVerification.Verify(pending);

            // WHY: Provider services are needed only to verify the completed source metadata.
            // They never enter the runtime annotation copied by the native convention or a cache.
            model.SetRuntimeAnnotation(
                GraphManifest.PendingAnnotationName,
                pending with { NativeFingerprints = Array.Empty<GraphPendingProviderFingerprint>() });
        }
        finally
        {
            GraphIndexOwnership.Release(model);
            GraphConstraintReconciler.Release(model);
        }

        return model;
    }
}

/// <summary>Checks only consumed model facts and never executes a graph or opens a connection.</summary>
internal static class GraphModelBindingVerification
{
    internal static void Verify(
        GraphPendingModelBindings pending
    )
    {
        if (!StringComparer.Ordinal.Equals(
                pending.Fingerprint,
                GraphManifest.Fingerprint(pending.SourceModel, pending.Descriptors))
            || !StringComparer.Ordinal.Equals(
                pending.Manifest,
                pending.SourceModel.FindAnnotation(GraphManifest.AnnotationName)
                    ?.Value as string)
            || pending.SourceModel.FindAnnotation(GraphDeclarationStore.AnnotationName) is not null
            || pending.NativeFingerprints.Any(item => !StringComparer.Ordinal.Equals(
                item.Fingerprint,
                item.Policy.Fingerprint(item.Descriptor))))
        {
            throw new GraphMappingException(
                GraphMappingFailureReason.ModelChangedAfterQualification,
                "A later convention changed graph-qualified metadata; place graph capture after that convention.");
        }
    }
}

/// <summary>Publishes bindings after native runtime conversion without retaining the design model.</summary>
internal sealed class GraphModelFinalizedConvention : IModelFinalizedConvention
{
    public IModel ProcessModelFinalized(
        IModel model
    )
    {
        if (model.FindRuntimeAnnotation(GraphManifest.PendingAnnotationName)
                ?.Value
            is not GraphPendingModelBindings pending)
        {
            return model;
        }

        try
        {
            GraphModelBindingVerification.Verify(pending);

            var runtimeDescriptors = pending
                .Descriptors
                .Select(descriptor => descriptor.Rebind(model))
                .ToArray();

            var designDescriptors = pending
                .Descriptors
                .Select(descriptor => descriptor.Rebind(pending.SourceModel))
                .ToArray();

            GraphModelMapping.Publish(model, runtimeDescriptors);

            if (!ReferenceEquals(model, pending.SourceModel))
            {
                GraphModelMapping.Publish(pending.SourceModel, designDescriptors);
            }
        }
        finally
        {
            model.RemoveRuntimeAnnotation(GraphManifest.PendingAnnotationName);
            pending.SourceModel.RemoveRuntimeAnnotation(GraphManifest.PendingAnnotationName);
        }

        return model;
    }
}
