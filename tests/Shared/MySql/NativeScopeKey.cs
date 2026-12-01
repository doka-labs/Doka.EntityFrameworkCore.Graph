namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Identifies a graph using both tenant and local graph components.</summary>
public readonly record struct NativeScopeKey(
    long Tenant,
    long Graph
);
