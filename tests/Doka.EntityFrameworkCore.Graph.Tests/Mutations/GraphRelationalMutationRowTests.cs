namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Checks detached row ownership and counted canonical-key witnesses without native IO.</summary>
public sealed class GraphRelationalMutationRowTests
{
    [Fact]
    public void Value_MutableMappedValues_AreDetachedAndDisposalReturnsAllReservations()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(MappingDefinitions.ConfigureBasic);
        var source = OfflineModelFixture.Source<BasicEdge>(OfflineModelFixture.Descriptor<BasicGraph>(context));
        var property = source.Metadata.FindProperty(nameof(BasicEdge.BinaryPayload))!;
        byte[] input = [1, 2, 3];
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 10 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var row = new GraphRelationalMutationRow(
            source,
            new Dictionary<IProperty, object?> { [property] = input },
            execution);

        // Act
        input[0] = 99;
        var snapshot = row.Value(property);
        var retained = execution.RetainedRecords;
        row.Dispose();
        row.Dispose();

        // Assert
        Assert.Equal(new byte[] { 1, 2, 3 }, Assert.IsType<byte[]>(snapshot));
        Assert.NotSame(input, snapshot);
        Assert.Equal(2, retained);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Throws<ObjectDisposedException>(() => row.Value(property));
    }

    [Fact]
    public void CaptureKey_RepeatedCanonicalKey_CaptureKeepsOneOriginalWitness()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(MappingDefinitions.ConfigureBasic);
        var source = OfflineModelFixture.Source<BasicNode>(OfflineModelFixture.Descriptor<BasicGraph>(context));
        var property = source.Metadata.FindProperty(nameof(BasicNode.Id))!;
        var key = source.Key!;
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 10 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var row = new GraphRelationalMutationRow(
            source,
            new Dictionary<IProperty, object?> { [property] = 17L },
            execution);

        // Act
        var first = row.CaptureKey(key, 17L);
        var repeated = row.CaptureKey(key, 99L);
        var found = row.TryGetKey(key, out var captured);
        var retained = execution.RetainedRecords;
        row.Dispose();

        // Assert
        Assert.Equal(17L, first);
        Assert.Same(first, repeated);
        Assert.Same(first, captured);
        Assert.True(found);
        Assert.Equal(4, retained);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public void CaptureKey_FailedKeyReservation_PreservesTheExistingRowWithoutLeakingATicket()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(MappingDefinitions.ConfigureBasic);
        var source = OfflineModelFixture.Source<BasicNode>(OfflineModelFixture.Descriptor<BasicGraph>(context));
        var property = source.Metadata.FindProperty(nameof(BasicNode.Id))!;
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 3 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var row = new GraphRelationalMutationRow(
            source,
            new Dictionary<IProperty, object?> { [property] = 17L },
            execution);

        // Act
        // WHY: This synchronous failure probe completes before the explicit row disposal below.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => row.CaptureKey(source.Key!, 17L));
        var found = row.TryGetKey(source.Key!, out _);
        var retained = execution.RetainedRecords;
        row.Dispose();

        // Assert
        Assert.IsType<GraphBudgetExceededException>(error);
        Assert.False(found);
        Assert.Equal(2, retained);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public void Constructor_FailedScalar_CaptureReturnsThePartialRowReservation()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(MappingDefinitions.ConfigureBasic);
        var source = OfflineModelFixture.Source<BasicNode>(OfflineModelFixture.Descriptor<BasicGraph>(context));
        var property = source.Metadata.FindProperty(nameof(BasicNode.Id))!;
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 10 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Act
        var error = Record.Exception(() => new GraphRelationalMutationRow(
            source,
            new Dictionary<IProperty, object?> { [property] = "wrong type" },
            execution));

        // Assert
        Assert.IsType<ArgumentException>(error);
        Assert.Equal(0, execution.RetainedRecords);
    }
}
