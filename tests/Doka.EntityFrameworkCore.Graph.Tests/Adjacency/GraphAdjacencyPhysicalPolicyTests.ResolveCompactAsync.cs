namespace Doka.EntityFrameworkCore.Graph.Tests.Adjacency;

public sealed partial class GraphAdjacencyPhysicalPolicyTests
{
    [Theory]
    [InlineData(0UL)]
    [InlineData(9223372036854775808UL)]
    [InlineData(18446744073709551615UL)]
    public async Task ResolveCompactAsync_CompactRead_PreservesUnsignedIdentityAndRejectsZero(
        ulong number
    )
    {
        // Arrange
        var probe = new CompactProbe { Reads = new Queue<ulong?>([number]) };
        ulong? resolved = null;

        // Act
        var error = await Record.ExceptionAsync(async () =>
        {
            resolved = await GraphAdjacencyMaintenance.ResolveCompactAsync(
                new CompactRows(probe),
                false,
                CancellationToken.None);
        });

        // Assert
        if (number == 0)
        {
            Assert.IsType<InvalidOperationException>(error);
        }
        else
        {
            Assert.Null(error);
            Assert.Equal(number, resolved);
        }

        Assert.Equal(0, probe.Allocations);
    }

    [Fact]
    public async Task ResolveCompactAsync_CompactMissingCoverage_CannotAllocate()
    {
        // Arrange
        var probe = new CompactProbe { Reads = new Queue<ulong?>([null]) };

        // Act
        var capturedException = await Record.ExceptionAsync(async ()
            => await GraphAdjacencyMaintenance.ResolveCompactAsync(
                new CompactRows(probe),
                false,
                CancellationToken.None));

        // Assert
        Assert.IsType<InvalidOperationException>(capturedException);

        Assert.Equal(0, probe.Allocations);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0UL)]
    [InlineData(8UL)]
    public async Task ResolveCompactAsync_CompactAllocation_RequiresPositiveMatchingPostRead(
        ulong? stored
    )
    {
        // Arrange
        var probe = new CompactProbe
        {
            Reads = new Queue<ulong?>([null, stored]),
            Allocation = new GraphAdjacencyCompactAllocation(7, null),
        };

        // Act
        var capturedException = await Record.ExceptionAsync(async ()
            => await GraphAdjacencyMaintenance.ResolveCompactAsync(
                new CompactRows(probe),
                true,
                CancellationToken.None));

        // Assert
        Assert.IsType<InvalidOperationException>(capturedException);

        Assert.Equal(1, probe.Allocations);
    }

    [Fact]
    public async Task ResolveCompactAsync_Compact_ConflictRemainsAttachedToTheCorrelatedRead()
    {
        // Arrange
        var conflict = new InvalidOperationException("native duplicate");
        var probe = new CompactProbe
        {
            Reads = new Queue<ulong?>([null, ulong.MaxValue]),
            Allocation = new GraphAdjacencyCompactAllocation(null, conflict),
        };

        // Act
        var actual = await GraphAdjacencyMaintenance.ResolveCompactAsync(
            new CompactRows(probe),
            true,
            CancellationToken.None);

        // Assert
        Assert.Equal(ulong.MaxValue, actual);
        Assert.Same(conflict, probe.ObservedConflict);
    }
}
