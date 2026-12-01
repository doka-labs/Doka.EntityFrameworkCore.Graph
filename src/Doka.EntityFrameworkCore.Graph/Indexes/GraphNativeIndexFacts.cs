namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Retains native physical suitability separately from EF uniqueness metadata.</summary>
internal sealed record GraphNativeIndexFacts(
    string EntityName,
    string Name,
    bool SupportsLeftPrefix,
    bool HasPrefixLengths,
    bool HasUnsupportedOptions,
    string? Reason
)
{
    public bool IsPrincipalKey { get; init; }
    public IReadOnlyList<string> Properties { get; init; } = [];
    public IReadOnlyList<bool>? Descending { get; init; }
    public IReadOnlyList<int>? PrefixLengths { get; init; }
    public string? Filter { get; init; }
    public bool IsUnique { get; init; }
    public bool FullText { get; init; }
    public bool Spatial { get; init; }
    public bool WithoutOverlaps { get; init; }
}
