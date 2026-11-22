namespace Doka.Graph.Tests;

/// <summary>Checks mutation input presence independently from a writer or host schema.</summary>
public sealed class GraphValueTests
{
    [Fact]
    public void GraphValue_DefaultInput_IsOmitted()
    {
        // Arrange
        var input = default(GraphValue<string?>);

        // Act
        var specified = input.IsSpecified;

        // Assert
        Assert.False(specified);
    }

    [Fact]
    public void GraphValue_NamedOmittedInput_HasNoReadableValue()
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
    public void GraphValue_ExplicitNull_RemainsSpecified()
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
    public void GraphValue_Explicit_DefaultValueRemainsSpecified()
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
    public void GraphValue_ExplicitValue_IsPreserved()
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
    public void Specified_PresenceWrapper_DoesNotCopyReferencedPayload()
    {
        // Arrange
        var payload = new[] { 1, 2, 3 };

        // Act
        var input = GraphValue.Specified(payload);

        // Assert
        Assert.Same(payload, input.Value);
    }
}
