namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostProofModelIndexTests
{
    // WHY: These finite name/key inputs are only read or copied; reuse their arrays across cases.
    private static readonly string[] s_namesGraphAddress0 = ["GraphAddress0"];
    private static readonly string[] s_namesGraphAddress0GraphAddress1 = ["GraphAddress0", "GraphAddress1"];
}
