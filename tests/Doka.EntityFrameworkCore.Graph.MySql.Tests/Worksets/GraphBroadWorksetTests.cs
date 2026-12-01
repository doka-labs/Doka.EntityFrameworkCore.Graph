namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Checks full native workset equality when node identities or graph scopes cannot form B-tree keys.</summary>
public sealed partial class GraphBroadWorksetTests
{
    private static readonly string[] s_expectedStringOperationIdSequence = ["OperationId", "Sequence"];
    private static readonly string[] s_expectedStringOperationIdG0Sequence = ["OperationId", "G0", "Sequence"];
    private readonly GraphDatabaseFixture _fixture;

    /// <summary>Initializes the service with the borrowed Host context.</summary>
    /// <param name="fixture">The selected native database fixture.</param>
    public GraphBroadWorksetTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }
}
