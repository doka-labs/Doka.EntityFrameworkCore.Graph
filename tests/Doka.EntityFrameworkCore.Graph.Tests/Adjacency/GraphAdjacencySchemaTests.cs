namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphAdjacencySchemaTests
{
    // WHY: These finite name/key inputs are only read or copied; reuse their arrays across cases.
    private static readonly string[] s_namesS0 = ["S0"];

    private static readonly string[] s_namesS0ActiveGenerationActiveShapeActiveProof =
    [
        "S0", "ActiveGeneration", "ActiveShape", "ActiveProof",
    ];

    private static readonly string[] s_namesS0Generation = ["S0", "Generation"];

    private static readonly string[] s_namesS0GenerationShapeDigestCoverageValidated =
    [
        "S0", "Generation", "ShapeDigest", "CoverageValidated",
    ];

    private static readonly string[] s_namesS0S1GenerationKindF0F1T0T1 =
    [
        "S0", "S1", "Generation", "Kind", "F0", "F1", "T0", "T1",
    ];

    private static readonly string[] s_namesS0S1GenerationKindFromNodeToNode =
    [
        "S0", "S1", "Generation", "Kind", "FromNode", "ToNode",
    ];

    private static readonly string[] s_namesS0S1GenerationL0 = ["S0", "S1", "Generation", "L0"];
    private static readonly string[] s_namesS0S1GenerationL0Kind = ["S0", "S1", "Generation", "L0", "Kind"];

    private static readonly string[] s_namesS0S1GenerationL0KindOrientation =
    [
        "S0", "S1", "Generation", "L0", "Kind", "Orientation",
    ];

    private static readonly string[] s_namesS0S1GenerationSource = ["S0", "S1", "Generation", "Source"];
    private static readonly string[] s_namesS0TargetGenerationTargetShape = ["S0", "TargetGeneration", "TargetShape"];
    private static readonly string[] s_namesScopeSlot = ["ScopeSlot"];
    private static readonly string[] s_namesTenantSourceIdStorageId = ["Tenant", "Source", "Id", "StorageId"];

    private static IEnumerable<string> ShapeStrings(
        JsonElement element
    )
    {
        if (element.ValueKind is JsonValueKind.String)
        {
            yield return element.GetString()!;
        }
        else if (element.ValueKind is JsonValueKind.Array)
        {
            // WHY: Traverse nested JSON lazily so each string is yielded before advancing to the next item.
            // ReSharper disable once ForeachCanBePartlyConvertedToQueryUsingAnotherGetEnumerator
            foreach (var item in element.EnumerateArray())
            {
                foreach (var value in ShapeStrings(item))
                {
                    yield return value;
                }
            }
        }
    }
}
