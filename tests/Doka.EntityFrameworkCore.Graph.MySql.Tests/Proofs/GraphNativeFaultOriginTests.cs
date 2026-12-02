namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Qualifies actual ADO origin separately from Host callback failures and whole-Host abort proof.</summary>
public sealed partial class GraphNativeFaultOriginTests
{
    private const string TargetSql = "UPDATE `OriginRows` SET `Value` = `Value` + 1 WHERE `Id` = 1";
    private const string DuplicateSql = "INSERT INTO `OriginDuplicates` (`Id`,`Value`) VALUES (1,99)";
    private const string SuppressedSql = "THIS IS DELIBERATELY NOT NATIVE SQL";
    private readonly GraphDatabaseFixture _fixture;

    /// <summary>Initializes the service with the borrowed Host context.</summary>
    /// <param name="fixture">The existing owner of isolated native databases and pinned server profiles.</param>
    public GraphNativeFaultOriginTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }
}
