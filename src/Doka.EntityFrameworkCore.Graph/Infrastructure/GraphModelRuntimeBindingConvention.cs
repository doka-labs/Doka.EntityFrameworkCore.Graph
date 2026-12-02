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
