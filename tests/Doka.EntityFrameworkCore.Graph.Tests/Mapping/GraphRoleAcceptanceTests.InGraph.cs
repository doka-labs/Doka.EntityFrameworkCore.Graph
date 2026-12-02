namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphRoleAcceptanceTests
{
    /// <summary>A fixed instance mapping rejects a different caller-supplied graph key without IO.</summary>
    [Fact]
    public void InGraph_FixedMapping_RejectsAnUnrelatedInstanceKey()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create();
        var access = context.Graph<FixedGraph>();
        var unrelated = new FamilyId(Guid.NewGuid());

        // Act
        var failure = Record.Exception(() => access.InGraph(unrelated));

        // Assert
        Assert.IsType<ArgumentException>(failure);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
