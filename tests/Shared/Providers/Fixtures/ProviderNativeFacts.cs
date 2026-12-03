namespace Doka.Graph.Providers.Tests;

internal sealed record ProviderNativeFacts(
    string Version,
    int Major,
    string? SourceId,
    int? DatabaseLevel
);
