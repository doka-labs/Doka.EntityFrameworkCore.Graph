namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Keeps a native verification service only until finalization; caches never retain it.</summary>
internal sealed record GraphPendingProviderFingerprint(
    IGraphProviderModelPolicy Policy,
    GraphModelDescriptor Descriptor,
    string Fingerprint
);
