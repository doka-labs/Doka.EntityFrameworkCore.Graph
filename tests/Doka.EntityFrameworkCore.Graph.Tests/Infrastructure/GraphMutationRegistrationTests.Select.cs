namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphMutationRegistrationTests
{
    [Theory]
    [InlineData(typeof(string))]
    [InlineData(typeof(IGraphProviderModelPolicy))]
    [InlineData(typeof(GraphMutationExecutor))]
    [InlineData(typeof(RegistrationExecutor))]
    [InlineData(typeof(GenericExecutor<>))]
    public void Select_MutationSelection_RequiresAClosedConcreteExecutorType(
        Type type
    )
    {
        // Arrange
        var original = Extension(null);

        // Act
        var error = Record.Exception(() => Select(original, type));

        // Assert
        Assert.Equal(
            "mutationExecutorType",
            Assert.IsType<ArgumentException>(error)
                .ParamName);
    }
}
