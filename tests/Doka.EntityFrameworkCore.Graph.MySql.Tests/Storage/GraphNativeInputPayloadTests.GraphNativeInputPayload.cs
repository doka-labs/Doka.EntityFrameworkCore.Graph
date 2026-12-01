namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeInputPayloadTests
{
    /// <summary>Rejects each independently invalid bound or unsupported input before native replay.</summary>
    /// <param name="scenario">The invalid operation contract tested by this case.</param>
    /// <param name="expectedFailure">The exact established rejection type.</param>
    [Theory]
    [InlineData("write-too-small", typeof(GraphMutationRejectedException))]
    [InlineData("read-too-small", typeof(GraphMutationRejectedException))]
    [InlineData("write-zero", typeof(ArgumentOutOfRangeException))]
    [InlineData("read-over-capacity", typeof(ArgumentOutOfRangeException))]
    [InlineData("unsupported-object", typeof(GraphMutationRejectedException))]
    [InlineData("unsupported-memory", typeof(GraphMutationRejectedException))]
    public void GraphNativeInputPayload_InvalidPayloadContract_RejectsBeforeReplay(
        string scenario,
        Type expectedFailure
    )
    {
        // Arrange
        var captured = Capture(new byte[128]);
        var payload = captured.WriteInputPayload(MaximumBytes);
        Action operation = scenario switch
        {
            "write-too-small" => () => captured.WriteInputPayload(payload.Length - 1),
            "read-too-small" => () => MySqlGraphNativeParameter.ReadInputPayload(payload, payload.Length - 1),
            "write-zero" => () => captured.WriteInputPayload(0),
            "read-over-capacity" => () => MySqlGraphNativeParameter.ReadInputPayload(payload, Array.MaxLength + 1),
            "unsupported-object" => () => Capture(new object())
                .WriteInputPayload(MaximumBytes),
            "unsupported-memory" => () => Capture(new ReadOnlyMemory<byte>([1, 2, 3]))
                .WriteInputPayload(MaximumBytes),
            _ => throw new ArgumentOutOfRangeException(nameof(scenario)),
        };

        // Act
        var failure = Record.Exception(operation);

        // Assert
        Assert.IsType(expectedFailure, failure);
    }
}
