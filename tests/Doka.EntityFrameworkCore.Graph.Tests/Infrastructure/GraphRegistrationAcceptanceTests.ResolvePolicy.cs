namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphRegistrationAcceptanceTests
{
    /// <summary>Rejects each independently invalid native policy selection before execution.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ResolvePolicy_MissingNativePolicyOrWrongActualProvider_IsRejected(
        bool wrongProvider
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(MappingDefinitions.ConfigureBasic);
        var options = context.GetService<IDbContextOptions>();
        var extension = options.FindExtension<GraphOptionsExtension>()!;
        var actual = context
            .GetService<IEnumerable<IGraphProviderModelPolicy>>()
            .ToArray();

        var provider = context.GetService<IDatabaseProvider>();

        // Act
        var captured = Record.Exception(() => extension.ResolvePolicy(
            wrongProvider
                ? actual
                : [],
            wrongProvider
                ? new ForeignDatabaseProvider()
                : provider,
            options));

        // Assert
        var error = Assert.IsType<InvalidOperationException>(captured);
        Assert.Contains("actual native", error.Message, StringComparison.Ordinal);
        var registration = Assert.Single(actual);
        Assert.Equal(
            "Doka.EntityFrameworkCore.MySql",
            registration
                .ProviderName);
    }
}
