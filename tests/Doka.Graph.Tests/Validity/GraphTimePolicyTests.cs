namespace Doka.Graph.Tests;

/// <summary>Checks UTC interpretation and stored precision independently from persistence.</summary>
public sealed partial class GraphTimePolicyTests
{
    private static readonly DateTime s_originUtc = new(
        2026,
        10,
        1,
        12,
        0,
        0,
        DateTimeKind.Utc);
}
