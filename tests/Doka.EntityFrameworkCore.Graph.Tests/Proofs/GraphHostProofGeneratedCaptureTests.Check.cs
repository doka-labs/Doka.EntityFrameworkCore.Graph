namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostProofGeneratedCaptureTests
{
    [Fact]
    public void Check_FrozenAdmission_UsesPreflightValuesEvenIfTrackingAlreadyChangedBeforeConstruction()
    {
        // Arrange
        using var fixture = new HostProofTestFixture();
        var call = fixture.AddNode();
        var selection = fixture.State.Index.Find(call.Node.EntityType)
            ?? throw new InvalidOperationException("The selected test entry is missing.");

        var writes = selection
            .Properties
            .Select(item => item.Metadata)
            .ToArray();

        var frozen = writes.ToDictionary(property => property, property => call.Node.GetCurrentValue(property));
        var identity = call.Node.EntityType.FindProperty(nameof(BasicNode.Id))
            ?? throw new InvalidOperationException("The actual identity property is missing.");

        fixture
            .Context
            .ChangeTracker
            .Entries<BasicNode>()
            .Single()
            .Entity
            .Id = 12;

        var outputs = new[] { new GraphHostProofOutputSlot(call.Node, StorageOutput(fixture, call.Node)) };
        var admission = new GraphHostProofEntryAdmission(call.Node, [EntityState.Added], writes, frozen);
        frozen[identity] = 12L;

        // Act
        var error = Record.Exception(() => admission.Check(selection, outputs));

        // Assert
        var rejection = Assert.IsType<GraphQueryException>(error);
        Assert.Equal(GraphQueryFailureReason.InvalidRequest, rejection.Reason);
        Assert.Contains("preflight value changed", rejection.Message, StringComparison.Ordinal);
        Assert.Equal(12L, call.Node.GetCurrentValue(identity));
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Check_ActualAdmission_DetachesShallowBinarySnapshotsWithoutReplacingHostEquality(
        bool frozen
    )
    {
        // Arrange
        using var fixture = new HostProofTestFixture(configure: ConfigureBinarySnapshots);
        byte[] bytes = [1, 2];
        fixture.Context.Add(
            new BasicEdge
            {
                GraphId = Guid.Empty,
                FromId = 11,
                ToId = 22,
                BinaryPayload = bytes,
            });

        var adapter = fixture
            .Context
            .GetService<IUpdateAdapterFactory>()
            .Create();

        var entry = adapter.Entries.Single(item => item.EntityType.ClrType == typeof(BasicEdge));
        var selection = fixture.State.Index.Find(entry.EntityType)
            ?? throw new InvalidOperationException("The actual selected edge is missing.");

        var property = entry.EntityType.FindProperty(nameof(BasicEdge.BinaryPayload))
            ?? throw new InvalidOperationException("The actual binary property is missing.");

        var comparer = property.GetValueComparer()
            ?? throw new InvalidOperationException("The deliberately shallow Host comparer is missing.");

        var writes = selection
            .Properties
            .Select(item => item.Metadata)
            .ToArray();

        var values = writes.ToDictionary(item => item, entry.GetCurrentValue);
        var admission = frozen
            ? new GraphHostProofEntryAdmission(entry, [EntityState.Added], writes, values)
            : new GraphHostProofEntryAdmission(entry, [EntityState.Added], writes);

        var outputs = selection
            .GeneratedOutputs
            .Where(item => entry.HasTemporaryValue(item.Metadata)
                || entry.IsStoreGenerated(item.Metadata)
                || entry.IsConceptualNull(item.Metadata))
            .Select(item => new GraphHostProofOutputSlot(entry, item))
            .ToArray();

        var shallow = ReferenceEquals(bytes, comparer.Snapshot(bytes));
        var sameContentsEqual = comparer.Equals(bytes, new byte[] { 1, 2 });

        // Act
        bytes[0] = 9;
        var error = Record.Exception(() => admission.Check(selection, outputs));

        // Assert
        Assert.True(shallow);
        Assert.True(sameContentsEqual);
        Assert.Contains(selection.Properties, item => ReferenceEquals(item.Metadata, property));
        Assert.Same(bytes, entry.GetCurrentValue(property));
        Assert.Equal(
            GraphQueryFailureReason.InvalidRequest,
            Assert.IsType<GraphQueryException>(error)
                .Reason);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
