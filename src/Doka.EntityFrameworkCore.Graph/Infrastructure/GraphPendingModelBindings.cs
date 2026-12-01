namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Exists only between capture and final publication; it is never retained by runtime caches.</summary>
internal sealed record GraphPendingModelBindings(
    IModel SourceModel,
    IReadOnlyList<GraphModelDescriptor> Descriptors,
    string Fingerprint,
    string Manifest,
    IReadOnlyList<GraphPendingProviderFingerprint> NativeFingerprints
);
