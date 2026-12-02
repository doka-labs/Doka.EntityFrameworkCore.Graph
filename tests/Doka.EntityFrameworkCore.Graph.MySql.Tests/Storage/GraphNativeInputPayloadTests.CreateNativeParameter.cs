namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeInputPayloadTests
{
    /// <summary>Replaying one parameter cannot mutate the retained input used by another replay.</summary>
    /// <param name="caseId">The serializable identity of the accepted native value variant.</param>
    [Theory]
    [MemberData(nameof(Values))]
    public void CreateNativeParameter_ReplayedPayload_CannotMutateItsRetainedInput(
        NativeValueCase caseId
    )
    {
        // Arrange
        var value = CreateNativeValue(caseId);
        var expected = value is byte[] binary
            ? binary.ToArray()
            : value;

        var payload = Capture(value)
            .WriteInputPayload(MaximumBytes);

        var restored = MySqlGraphNativeParameter.ReadInputPayload(payload, MaximumBytes);

        // Act
        var first = restored.CreateNativeParameter();

        if (first.Value is byte[] bytes)
        {
            Array.Fill(bytes, (byte)88);
        }
        else
        {
            first.Value = "poison";
        }

        var second = restored.CreateNativeParameter();

        // Assert
        AssertExactValue(expected, second.Value);
    }
}
