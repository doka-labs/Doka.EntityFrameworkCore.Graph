namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostProofGeneratedCaptureTests
{
    [Fact]
    public void Constructor_OutputPropagation_CannotInventAPrincipalRelationship()
    {
        // Arrange
        using var fixture = new HostProofTestFixture();
        var call = fixture.AddNode();
        var selected = StorageOutput(fixture, call.Node);

        // Act
        var error = Record.Exception(() => new GraphHostProofOutputSlot(
            call.Node,
            selected,
            principal: call.Node,
            principalProperty: selected.Metadata));

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.InvalidRequest,
            Assert.IsType<GraphQueryException>(error)
                .Reason);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("foreign")]
    [InlineData("unselected")]
    public void Constructor_FrozenAdmission_RequiresTheCompleteExactSelectedPropertyDictionary(
        string kind
    )
    {
        // Arrange
        using var fixture = new HostProofTestFixture();
        using var foreign = new HostProofTestFixture(
            configure: model =>
                model
                    .Entity<BasicNode>()
                    .ToTable("ForeignAdmissionNodes"));

        var call = fixture.AddNode();
        var selection = fixture.State.Index.Find(call.Node.EntityType)
            ?? throw new InvalidOperationException("The selected test entry is missing.");

        var writes = selection
            .Properties
            .Select(item => item.Metadata)
            .ToArray();

        var frozen = writes.ToDictionary(property => property, property => call.Node.GetCurrentValue(property));

        if (kind is "missing")
        {
            frozen.Remove(writes[0]);
        }
        else
        {
            var property = kind is "foreign"
                ? foreign.Context.Model.FindEntityType(typeof(BasicNode))!.FindProperty(writes[0].Name)!
                : call.Node.EntityType.FindProperty(nameof(BasicNode.Revision))!;

            frozen.Add(property, 0L);
        }

        // Act
        var error = Record.Exception(() =>
            new GraphHostProofEntryAdmission(call.Node, [EntityState.Added], writes, frozen));

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.InvalidRequest,
            Assert.IsType<GraphQueryException>(error)
                .Reason);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
        Assert.Equal(0, foreign.Guard.OpenAttempts);
    }
}
