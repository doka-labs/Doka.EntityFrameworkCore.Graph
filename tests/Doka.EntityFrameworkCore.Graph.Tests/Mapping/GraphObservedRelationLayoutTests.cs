namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Checks exact incoming principal metadata without granting or executing a source read.</summary>
public sealed partial class GraphObservedRelationLayoutTests
{
    // WHY: These finite name/key inputs are only read or copied; reuse their arrays across cases.
    private static readonly string[] s_namesAltBAltA = ["AltB", "AltA"];
    private static readonly string[] s_namesId = ["Id"];
    private static readonly string[] s_namesL0P0P1P2 = ["L0", "P0", "P1", "P2"];
    private static readonly string[] s_namesStorageId = ["StorageId"];
    private static readonly string[] s_namesStorageIdAltAAltBId = ["StorageId", "AltA", "AltB", "Id"];
}
