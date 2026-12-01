namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Exercises finite coverage binding without executing a database operation or minting a permit.</summary>
public sealed partial class GraphHostReadProofMappingTests
{
    // WHY: These finite name/key inputs are only read or copied; reuse their arrays across cases.
    private static readonly long[] s_keys13And17 = [13L, 17L];
    private static readonly long[] s_keys7And11 = [7L, 11L];

    internal static readonly byte[] StructuralFixedKey = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16];
}
