namespace Doka.Graph;

/// <summary>Stores a reduced rate and its exact intercept, independent of a reference-origin representation.</summary>
internal readonly record struct GraphDurationFunction(
    Int128 Intercept,
    long ChangeTicks,
    long ElapsedTicks
);
