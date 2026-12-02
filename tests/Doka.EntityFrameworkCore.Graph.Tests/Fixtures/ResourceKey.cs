namespace Doka.EntityFrameworkCore.Graph.Tests;

public readonly record struct ResourceKey(
    byte Kind,
    long LocalId
);
