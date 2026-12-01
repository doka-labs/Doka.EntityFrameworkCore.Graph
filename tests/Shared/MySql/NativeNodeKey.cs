namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Identifies a node using both kind and a bounded native string component.</summary>
public readonly record struct NativeNodeKey(
    int Kind,
    string Local
);
