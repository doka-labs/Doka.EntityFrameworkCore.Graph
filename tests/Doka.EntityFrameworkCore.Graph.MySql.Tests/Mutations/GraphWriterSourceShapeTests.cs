namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Qualifies fixed writer source shapes without publishing a production writer capability.</summary>
public sealed partial class GraphWriterSourceShapeTests
{
    private static readonly string[] s_expectedStringGraphIdFromStorageId = ["GraphId", "FromStorageId"];
    private static readonly string[] s_expectedStringGraphIdToStorageId = ["GraphId", "ToStorageId"];
    private static readonly string[] s_expectedStringGraphIdStorageId = ["GraphId", "StorageId"];

    private static readonly string[] s_expectedStringTenantIdGraphIdStorageId =
        ["TenantId", "GraphId", "StorageId"];

    private static readonly string[] s_expectedStringTenantIdGraphId = ["TenantId", "GraphId"];

    private static readonly string[] s_expectedStringTenantIdGraphIdFromStorageIdTenantIdGraphIdToStorageId =
        ["TenantId,GraphId,FromStorageId", "TenantId,GraphId,ToStorageId"];

    private static readonly Guid s_primaryId = WriterReadBasisFixture.PrimaryNodeId;
    private readonly ITestOutputHelper _output;
    private readonly GraphDatabaseFixture _servers;

    /// <summary>Uses owned native databases and records exact candidate and lock evidence.</summary>
    public GraphWriterSourceShapeTests(
        GraphDatabaseFixture servers,
        ITestOutputHelper output
    )
    {
        _servers = servers;
        _output = output;
    }
}
