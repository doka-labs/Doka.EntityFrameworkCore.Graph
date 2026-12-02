namespace Doka.EntityFrameworkCore.Graph.Tests.Adjacency;

public sealed partial class GraphAdjacencyPhysicalPolicyTests
{
    [Theory]
    [InlineData(0UL, false)]
    [InlineData(18446744073709551615UL, false)]
    [InlineData(9223372036854775808UL, true)]
    public void TryNextOnlineRevision_ReceiptRevision_PreservesUnsignedRangeAndRejectsExhaustion(
        ulong previous,
        bool accepted
    )
    {
        // Arrange
        const ulong maximum = ulong.MaxValue;

        // Act
        var actual = GraphAdjacencyMaintenance.TryNextOnlineRevision(previous, maximum, out var next);

        // Assert
        Assert.Equal(accepted, actual);
        Assert.Equal(
            accepted
                ? previous + 1
                : 0,
            next);
    }
}
