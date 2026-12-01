namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeInputPayloadTests
{
    /// <summary>Clones an ordinary mapped binary value independently of subsequent Host mutations.</summary>
    [Fact]
    public void SnapshotMappedValue_MappedSnapshot_DetachesOrdinaryBinaryInput()
    {
        // Arrange
        var mapping = new ByteArrayTypeMapping("varbinary(32)", DbType.Binary, 32);
        var property = MappedProperty(mapping);
        byte[] original = [1, 2, 3];

        // Act
        var snapshot = MySqlGraphNativeParameter.SnapshotMappedValue(property, original);
        Array.Fill(original, (byte)99);

        // Assert
        Assert.Equal(new byte[] { 1, 2, 3 }, Assert.IsType<byte[]>(snapshot));
        Assert.NotSame(original, snapshot);
    }

    /// <summary>Replays sealed mapped inputs without interpreting their private carrier as a Host value.</summary>
    [Fact]
    public void SnapshotMappedValue_MappedSnapshot_PreservesSealedReplayAndDetachesItsBinaryValue()
    {
        // Arrange
        var mapping = new ByteArrayTypeMapping("varbinary(32)", DbType.Binary, 32);
        var property = MappedProperty(mapping);
        byte[] original = [4, 5, 6];
        var captured = new MySqlGraphNativeParameter(Parameter(original), mapping);
        var retained = captured.RetainValue(mapping);

        // Act
        var snapshot = MySqlGraphNativeParameter.SnapshotMappedValue(property, retained);
        Array.Fill(original, (byte)99);
        var replay = MySqlGraphNativeParameter.ReplayParameter(snapshot, "@retained");

        // Assert
        Assert.NotNull(replay);
        Assert.Equal("@retained", replay.ParameterName);
        Assert.Equal(new byte[] { 4, 5, 6 }, Assert.IsType<byte[]>(replay.Value));
        Assert.NotSame(original, replay.Value);
    }

    /// <summary>Rejects another mapped parameter even when the two declared store types look equivalent.</summary>
    [Fact]
    public void SnapshotMappedValue_MappedSnapshot_RejectsReplayFromAnotherMappingInstance()
    {
        // Arrange
        var original = new ByteArrayTypeMapping("varbinary(32)", DbType.Binary, 32);
        var different = new ByteArrayTypeMapping("varbinary(32)", DbType.Binary, 32);
        var property = MappedProperty(different);
        var captured = new MySqlGraphNativeParameter(Parameter(new byte[] { 7, 8 }), original);
        var retained = captured.RetainValue(original);

        // Act
        var failure = Record.Exception(() => MySqlGraphNativeParameter.SnapshotMappedValue(property, retained));

        // Assert
        var rejected = Assert.IsType<GraphMutationRejectedException>(failure);
        Assert.Equal(GraphMutationRejectionReason.StateInvariantViolation, rejected.Reason);
    }
}
