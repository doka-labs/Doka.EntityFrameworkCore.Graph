namespace Doka.Graph;

/// <summary>Owns normalized raw declaration meaning without an operational DateTime clipping step.</summary>
internal readonly record struct GraphRawDurationSection(
    GraphTimeWindow Window,
    GraphDurationFunction Function
);
