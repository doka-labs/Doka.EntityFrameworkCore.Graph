namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphAdmittedSourceLayoutTests
{
    /// <summary>A real role on another child cannot substitute an admitted child's owner binding.</summary>
    [Fact]
    public void AdmittedLayout_AdmittedFactory_RejectsForeignRoleAndForeignDefinitionWithoutSourceGuessing()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => Configure(model, false, complete: false));
        var definition = OfflineModelFixture.Descriptor<ImageGraph>(context);
        var children = definition
            .Sources
            .Where(source => GraphSourceScope.IsAuxiliary(source.Kind))
            .ToArray();

        var layout = GraphWorksetDescriptor.AdmittedLayout(
            definition,
            children[0],
            GraphSourceScope.OwnerRole(children[0]));

        var other = definition.Rebind(context.Model);

        // Act
        var roleFailure = Record.Exception(() => GraphWorksetDescriptor.AdmittedLayout(
            definition,
            children[0],
            GraphSourceScope.OwnerRole(children[1])));

        var definitionFailure = Record.Exception(() => layout.RequireDefinition(other));
        var sourceFailure = Record.Exception(() => GraphSourceScope.RequiresOwnerImage(
            definition,
            children[0]

                // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
                // ReSharper disable once AccessToDisposedClosure
                .Rebind(context.Model)));

        // Assert
        Assert.IsType<GraphMappingException>(roleFailure);
        Assert.IsType<GraphMappingException>(definitionFailure);
        Assert.IsType<GraphMappingException>(sourceFailure);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
