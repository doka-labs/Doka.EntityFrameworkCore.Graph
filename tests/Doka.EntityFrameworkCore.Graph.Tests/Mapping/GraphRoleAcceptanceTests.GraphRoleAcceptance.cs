namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphRoleAcceptanceTests
{
    /// <summary>Explicit null remains distinguishable from omitted data when reading its value.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GraphRoleAcceptance_OptionalDataValue_PreservesItsExplicitPresence(
        bool specified
    )
    {
        // Arrange
        var input = specified
            ? GraphValue.Specified<string?>(null)
            : GraphValue.Omitted<string?>();

        var value = "unread";

        // Act
        var failure = Record.Exception(() => value = input.Value);

        // Assert
        Assert.Equal(specified, input.IsSpecified);
        if (specified)
        {
            Assert.Null(failure);
            Assert.Null(value);
        }
        else
        {
            Assert.IsType<InvalidOperationException>(failure);
        }
    }
}
