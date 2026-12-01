namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Checks protected endpoint comparison domains with source-preserving native operands.</summary>
public sealed partial class GraphNativeEndpointColumnDomainTests
{
    private static readonly bool[] s_expectedBoolTrueFalseTrue = [true, false, true];
    private readonly GraphDatabaseFixture _fixture;

    public GraphNativeEndpointColumnDomainTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }
}
