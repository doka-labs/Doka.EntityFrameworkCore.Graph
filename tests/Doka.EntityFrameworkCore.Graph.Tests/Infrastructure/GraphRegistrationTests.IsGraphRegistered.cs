namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphRegistrationTests
{
    [Theory]
    [MemberData(nameof(Providers))]
    public void IsGraphRegistered_NativeProviderWithUseGraphs_ReturnsTrue(
        string provider
    )
    {
        // Arrange
        var options = Options(provider, true);

        // Act
        var registered = GraphRegistration.IsGraphRegistered(options);

        // Assert
        Assert.True(registered);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public void IsGraphRegistered_NativeProviderWithoutUseGraphs_ReturnsFalse(
        string provider
    )
    {
        // Arrange
        var options = Options(provider, false);

        // Act
        var registered = GraphRegistration.IsGraphRegistered(options);

        // Assert
        Assert.False(registered);
    }

    [Fact]
    public void IsGraphRegistered_OptionsWithoutAnyProvider_ReturnsFalse()
    {
        // Arrange
        var options = new DbContextOptionsBuilder<MappingContext>().Options;

        // Act
        var registered = GraphRegistration.IsGraphRegistered(options);

        // Assert
        Assert.False(registered);
    }

    [Fact]
    public void IsGraphRegistered_RepeatedCalls_LeaveTheOptionsUnchanged()
    {
        // Arrange
        var options = Options("sqlite", true);
        var before = options.Extensions.ToArray();

        // Act
        var first = GraphRegistration.IsGraphRegistered(options);
        var second = GraphRegistration.IsGraphRegistered(options);

        // Assert
        Assert.True(first);
        Assert.True(second);
        Assert.Equal(before, options.Extensions);
    }

    [Fact]
    public void IsGraphRegistered_NullOptions_ThrowsArgumentNullException()
    {
        // Arrange
        IDbContextOptions options = null!;

        // Act
        var exception = Assert.Throws<ArgumentNullException>(() => GraphRegistration.IsGraphRegistered(options));

        // Assert
        Assert.Equal("options", exception.ParamName);
    }
}
