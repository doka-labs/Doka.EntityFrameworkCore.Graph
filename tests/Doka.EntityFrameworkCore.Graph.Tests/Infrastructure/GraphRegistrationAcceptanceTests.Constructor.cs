namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphRegistrationAcceptanceTests
{
    [Theory]
    [InlineData(typeof(string))]
    [InlineData(typeof(IConventionSetPlugin))]
    [InlineData(typeof(AbstractConventionPlugin))]
    public void Constructor_NativeConventionRegistration_RequiresAConcretePlugin(
        Type type
    )
    {
        // Arrange
        var extension = NativeExtension();

        // Act
        var capturedError = Record.Exception(() => new GraphOptionsExtension(
            extension.ProviderPolicyType,
            nativeConventionType: type));

        // Assert
        var error = Assert.IsType<ArgumentException>(capturedError);

        Assert.Equal("nativeConventionType", error.ParamName);
    }
}
