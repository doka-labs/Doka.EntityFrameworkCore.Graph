namespace Doka.Graph.Testing;

internal sealed record GraphScaleStage(
    string Name,
    IReadOnlyDictionary<string, long> Native
);
