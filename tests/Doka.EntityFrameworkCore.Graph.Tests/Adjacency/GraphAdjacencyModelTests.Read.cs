namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphAdjacencyModelTests
{
    [Fact]
    public void Read_OpaqueTimeConversion_KeepsCompiledQualificationExplicit()
    {
        // Arrange
        var offset = TimeSpan.FromHours(3);

        // WHY: A separate closure keeps the converter from sharing the later assertion's captured DbContext.
        var converter = OffsetConverter(offset);
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureBasic(model);
            model.HasGraph<BasicGraph>(graph => graph
                .Adjacency(storage => storage.ToTables("Opaque"))
                .Time(time => time.UseInputConverter(converter)));
        });

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => GraphCompiledModelBindings.Read(context.Model, typeof(BasicGraph)));

        // Assert
        Assert.Equal(
            GraphMappingFailureReason.CompiledProfileUnsupported,
            Assert.IsType<GraphMappingException>(error)
                .Reason);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
