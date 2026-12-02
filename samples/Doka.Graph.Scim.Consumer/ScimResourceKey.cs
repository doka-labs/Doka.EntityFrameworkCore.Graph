namespace Doka.Graph.Scim.Consumer;

/// <summary>Preserves the resource kind and opaque case-exact wire identifier.</summary>
/// <param name="Kind">The resource kind within its declared schema.</param>
/// <param name="Id">The original wire ID; no UUID parsing or normalization is performed.</param>
public readonly record struct ScimResourceKey(
    byte Kind,
    string Id
);
