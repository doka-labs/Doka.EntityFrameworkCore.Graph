namespace Doka.Graph;

/// <summary>Describes existing ownership in a stack-backed release group, without acquiring a lease.</summary>
internal readonly record struct GraphRetainedRelease(
    long Count,
    GraphRetainedRole Role
);
