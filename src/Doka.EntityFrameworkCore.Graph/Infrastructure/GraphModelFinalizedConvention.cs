namespace Doka.EntityFrameworkCore.Graph;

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
