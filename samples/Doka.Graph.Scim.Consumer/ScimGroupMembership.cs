namespace Doka.Graph.Scim.Consumer;

/// <summary>Exposes one deduplicated groups-view entry, retaining direct membership precedence.</summary>
/// <param name="Value">The original Group wire ID.</param>
/// <param name="Display">The explicitly requested current Host display data.</param>
/// <param name="IsDirect">Whether a direct relationship also exists.</param>
public sealed record ScimGroupMembership(
    string Value,
    string Display,
    bool IsDirect
);
