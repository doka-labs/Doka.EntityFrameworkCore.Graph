namespace Doka.Graph.Tests;

/// <summary>Checks mutation input presence independently from a writer or host schema.</summary>
public sealed class GraphValueTests
{
    [Fact]
    public void DefaultInputIsOmitted()
    {
        // Arrange
        var input = default(GraphValue<string?>);

        // Act
        var specified = input.IsSpecified;

        // Assert
        Assert.False(specified);
    }

    [Fact]
    public void NamedOmittedInputHasNoReadableValue()
    {
        // Arrange
        var input = GraphValue.Omitted<int>();

        // Act
        var error = Record.Exception(() => input.Value);

        // Assert
        Assert.IsType<InvalidOperationException>(error);
        Assert.False(input.IsSpecified);
    }

    [Fact]
    public void ExplicitNullRemainsSpecified()
    {
        // Arrange
        var input = GraphValue.Specified<string?>(null);

        // Act
        var value = input.Value;

        // Assert
        Assert.True(input.IsSpecified);
        Assert.Null(value);
    }

    [Fact]
    public void ExplicitDefaultValueRemainsSpecified()
    {
        // Arrange
        var input = GraphValue.Specified(0);

        // Act
        var value = input.Value;

        // Assert
        Assert.True(input.IsSpecified);
        Assert.Equal(0, value);
    }

    [Fact]
    public void ExplicitValueIsPreserved()
    {
        // Arrange
        var input = GraphValue.Specified<string>("present");

        // Act
        var value = input.Value;

        // Assert
        Assert.True(input.IsSpecified);
        Assert.Equal("present", value);
    }

    [Fact]
    public void PresenceWrapperDoesNotCopyReferencedPayload()
    {
        // Arrange
        var payload = new[] { 1, 2, 3 };

        // Act
        var input = GraphValue.Specified(payload);

        // Assert
        Assert.Same(payload, input.Value);
    }
}
