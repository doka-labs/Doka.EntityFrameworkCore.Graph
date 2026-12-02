namespace Doka.EntityFrameworkCore.Graph;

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
