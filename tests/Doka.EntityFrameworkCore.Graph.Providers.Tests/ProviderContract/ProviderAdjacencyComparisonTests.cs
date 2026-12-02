namespace Doka.Graph.Providers.Tests;

/// <summary>Compares complete direct/native/compact public workloads on the selected native engines.</summary>
public sealed partial class ProviderAdjacencyComparisonTests
{
    private readonly ProviderDatabaseFixture _fixture;
    private readonly ITestOutputHelper _output;

    public ProviderAdjacencyComparisonTests(
        ProviderDatabaseFixture fixture,
        ITestOutputHelper output
    )
    {
        _fixture = fixture;
        _output = output;
    }
}
