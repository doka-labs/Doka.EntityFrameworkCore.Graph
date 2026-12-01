namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostReadProofCompiledModelTests
{
    /// <summary>Preserves EF's documented generator restriction instead of inventing compiled global filters.</summary>
    [Fact]
    public void Generate_ActualEfGenerator_RejectsASourceWithAGlobalFilter()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var ordinary = fixture.Create(model =>
        {
            GraphHostReadProofMappingTests.ConfigureSourceBindings(model, sourcePredicate: false);
            model
                .Entity<GraphHostReadProofMappingTests.BoundSourceNode>()
                .HasQueryFilter(row => row.Enabled);
        });

        using var services = GraphModelParityTests.DesignServices(ordinary);

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => Generate(
            ordinary,

            // WHY: Record.Exception reads services synchronously, before they are disposed.
            // ReSharper disable once AccessToDisposedClosure
            services));

        // Assert
        Assert.Contains(
            "query filter",
            Assert.IsType<InvalidOperationException>(failure)
                .Message,
            StringComparison.OrdinalIgnoreCase);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
