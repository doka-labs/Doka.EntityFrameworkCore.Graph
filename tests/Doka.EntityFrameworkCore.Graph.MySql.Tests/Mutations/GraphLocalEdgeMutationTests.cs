namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Exercises actual typed input evaluation and local native edge mutation contracts.</summary>
public sealed partial class GraphLocalEdgeMutationTests
{
    internal static readonly GraphData<OptionalValues> OptionalData = new("local.optional");
    private readonly GraphDatabaseFixture _fixture;

    public GraphLocalEdgeMutationTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }
}
