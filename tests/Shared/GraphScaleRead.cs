namespace Doka.Graph.Testing;

internal sealed record GraphScaleRead(
    bool Forward,
    bool Reverse,
    int? Hops
);
