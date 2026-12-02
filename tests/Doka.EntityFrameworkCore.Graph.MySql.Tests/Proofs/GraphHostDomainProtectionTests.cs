namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Exercises real Host proof-owner locks and separate ordinary/current observations.</summary>
public sealed partial class GraphHostDomainProtectionTests
{
    private static readonly string[] s_expectedStringOnoff10 = ["ON", "OFF", "1", "0"];
    private static readonly bool[] s_expectedBoolTrueFalse = [true, false];
    private static readonly bool[] s_expectedBoolTrueFalseFalseTrue = [true, false, false, true];

    private readonly GraphDatabaseFixture _fixture;
    private readonly ITestOutputHelper _output;

    /// <summary>Uses shared Testcontainers servers with a separate owned database for every case.</summary>
    /// <param name="fixture">The native database fixture.</param>
    /// <param name="output">Captures exact native session facts without connection options.</param>
    public GraphHostDomainProtectionTests(
        GraphDatabaseFixture fixture,
        ITestOutputHelper output
    )
    {
        _fixture = fixture;
        _output = output;
    }
}
