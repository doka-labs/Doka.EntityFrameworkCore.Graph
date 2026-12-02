namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Identifies a complete composite graph domain.</summary>
public readonly record struct FeatureScope(
    long Tenant,
    long Graph
);
