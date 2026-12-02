namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostProofGeneratedCaptureTests
{
    /// <summary>Preserves the actual shallow Host comparer's equality under both expression execution modes.</summary>
    /// <param name="equal">Whether the independently allocated byte arrays have equal contents.</param>
    /// <param name="interpreted">Whether to interpret the configured expression instead of emitting code.</param>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Compile_BinaryPayloadComparer_PreservesBytewiseEqualityAcrossExecutionModes(
        bool equal,
        bool interpreted
    )
    {
        // Arrange
        using var fixture = new HostProofTestFixture(configure: ConfigureBinarySnapshots);
        var comparer = fixture
                .Context
                .Model
                .FindEntityType(typeof(BasicEdge))
                ?.FindProperty(nameof(BasicEdge.BinaryPayload))
                ?.GetValueComparer()
            ?? throw new InvalidOperationException("The configured binary payload comparer is missing.");

        var expression = (Expression<Func<byte[]?, byte[]?, bool>>)comparer.EqualsExpression;
        byte[] first = [1, 2];
        byte[] second = equal
            ? [1, 2]
            : [1, 3];

        // Act
        var actual = expression
            .Compile(preferInterpretation: interpreted)(first, second);

        // Assert
        Assert.Equal(equal, actual);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
