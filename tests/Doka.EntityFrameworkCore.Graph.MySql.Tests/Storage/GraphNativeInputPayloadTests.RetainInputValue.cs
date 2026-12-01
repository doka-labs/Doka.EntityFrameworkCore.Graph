namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeInputPayloadTests
{
    /// <summary>A retained native input can be replayed with the explicitly requested parameter name.</summary>
    /// <param name="caseId">The serializable identity of the accepted native value variant.</param>
    [Theory]
    [MemberData(nameof(Values))]
    public void RetainInputValue_RetainedInput_ReplaysWithItsRequestedName(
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
        var prior = restored.CreateNativeParameter();

        if (prior.Value is byte[] priorBytes)
        {
            Array.Fill(priorBytes, (byte)88);
        }
        else
        {
            prior.Value = "poison";
        }

        // Act
        // WHY: Retention must remain independent of a previously created parameter that the Host has changed.
        var input = restored.RetainInputValue();
        var renamed = MySqlGraphNativeParameter.ReplayParameter(input, "@replayed");

        // Assert
        Assert.NotNull(renamed);
        Assert.Equal("@replayed", renamed.ParameterName);
        AssertExactValue(expected, renamed.Value);
    }
}
