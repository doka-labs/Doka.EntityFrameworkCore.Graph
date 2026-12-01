namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Exercises actual physical range protection and closed native scalar pages.</summary>
public sealed partial class GraphNativePhysicalSourceTests
{
    private static readonly string[] s_expectedStringOneTwoThree = ["one", "two", "three"];
    private static readonly string[] s_expectedStringLetterFaceGrin = ["letter", "face", "grin"];
    private static readonly char[] s_expectedCharAud83Dud83D = ['A', (char)0xD83D, (char)0xD83D];
    private static readonly bool[] s_expectedBoolFalseTrueTrue = [false, true, true];
    private static readonly string[] s_expectedStringZeroTwoThree = ["zero", "two", "three"];
    private static readonly string[] s_expectedStringInside = ["inside"];
    private static readonly bool[] s_expectedBoolTrueTrueFalseFalse = [true, true, false, false];
    private static readonly bool[] s_expectedBoolTrueFalseFalseFalse = [true, false, false, false];
    private static readonly bool[] s_expectedBoolFalseFalseTrueFalse = [false, false, true, false];
    private static readonly bool[] s_expectedBoolTrueFalse = [true, false];
    private readonly GraphDatabaseFixture _fixture;

    public GraphNativePhysicalSourceTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }
}
