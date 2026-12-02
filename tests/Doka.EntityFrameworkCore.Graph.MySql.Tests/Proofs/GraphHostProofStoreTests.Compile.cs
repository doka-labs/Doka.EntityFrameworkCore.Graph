namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostProofStoreTests
{
    /// <summary>Preserves the configured Host equality under emitted and interpreted expression execution.</summary>
    /// <param name="equal">Whether the independently allocated byte arrays have equal contents.</param>
    /// <param name="interpreted">Whether to interpret the configured expression instead of emitting code.</param>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Compile_BinaryOwnerComparer_PreservesBytewiseEqualityAcrossExecutionModes(
        bool equal,
        bool interpreted
    )
    {
        // Arrange
        var model = new ModelBuilder();
        ConfigureBinaryOwner(model);
        var comparer = model
                .Entity<BinaryOwner>()
                .Property(row => row.Revision)
                .Metadata
                .GetValueComparer()
            ?? throw new InvalidOperationException("The configured binary owner comparer is missing.");

        var expression = (Expression<Func<byte[], byte[], bool>>)comparer.EqualsExpression;
        byte[] first = [1, 2];
        byte[] second = equal
            ? [1, 2]
            : [1, 3];

        // Act
        var actual = expression
            .Compile(preferInterpretation: interpreted)(first, second);

        // Assert
        Assert.Equal(equal, actual);
    }
}
