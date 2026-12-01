namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeInputPayloadTests
{
    /// <summary>Rejects each corrupt header or representation before native replay.</summary>
    /// <param name="payload">One independently prepared malformed payload.</param>
    [Theory]
    [MemberData(nameof(MalformedPayloads))]
    public void ReadInputPayload_MalformedPayload_IsRejectedBeforeReplay(
        byte[] payload
    )
    {
        // Arrange: The data provider supplies one independently prepared corrupt payload.

        // Act
        var failure = Record.Exception(() => MySqlGraphNativeParameter.ReadInputPayload(payload, Array.MaxLength));

        // Assert
        Assert.IsType<GraphMutationRejectedException>(failure);
    }

    /// <summary>Rejects each shorter prefix without treating it as a complete accepted payload.</summary>
    /// <param name="length">The independently selected shorter input length.</param>
    [Theory]
    [MemberData(nameof(TruncatedLengths))]
    public void ReadInputPayload_TruncatedPayload_IsRejectedBeforeReplay(
        int length
    )
    {
        // Arrange
        var payload = Capture(123L)
            .WriteInputPayload(MaximumBytes);

        var truncated = payload
            .AsSpan(0, length)
            .ToArray();

        // Act
        var failure = Record.Exception(() => MySqlGraphNativeParameter.ReadInputPayload(truncated, MaximumBytes));

        // Assert
        Assert.IsType<GraphMutationRejectedException>(failure);
    }
}
