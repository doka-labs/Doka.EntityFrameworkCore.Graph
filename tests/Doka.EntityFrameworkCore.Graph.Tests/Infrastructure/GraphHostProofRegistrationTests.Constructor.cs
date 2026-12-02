namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostProofRegistrationTests
{
    [Theory]
    [InlineData(typeof(string))]
    [InlineData(typeof(IGraphHostProofRegistration))]
    [InlineData(typeof(OpenRegistration<>))]
    public void Constructor_InvalidRegistrationTypes_AreRejectedByImmutableOptions(
        Type type
    )
    {
        // Arrange
        var native = HostProofTestFixture
            .NativeOptions()
            .Options
            .FindExtension<GraphOptionsExtension>()!;

        // Act
        var error = Record.Exception(() => new GraphOptionsExtension(
            native.ProviderPolicyType,
            hostProofRegistrationType: type));

        // Assert
        Assert.Equal(
            "hostProofRegistrationType",
            Assert.IsType<ArgumentException>(error)
                .ParamName);
    }
}
