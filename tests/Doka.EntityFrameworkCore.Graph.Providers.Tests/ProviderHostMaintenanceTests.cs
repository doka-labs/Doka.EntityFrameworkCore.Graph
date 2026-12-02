namespace Doka.Graph.Providers.Tests;

/// <summary>Checks derived-state maintenance and genuine Host saves under the same native transaction.</summary>
public sealed partial class ProviderHostMaintenanceTests
{
    private readonly ProviderDatabaseFixture _fixture;

    public ProviderHostMaintenanceTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    // WHY: Assert.Equal compares the expected and actual effects by record value equality.
    private sealed record HostDirectEffect(
        long Operation,

        // WHY: Assert.Equal compares the effects by value equality, so Kind is never read on its own.
        // ReSharper disable once NotAccessedPositionalProperty.Local
        GraphDirectEdgeChangeKind Kind,

        // WHY: Assert.Equal compares the effects by value equality, so Key is never read on its own.
        // ReSharper disable once NotAccessedPositionalProperty.Local
        long Key
    );
}
