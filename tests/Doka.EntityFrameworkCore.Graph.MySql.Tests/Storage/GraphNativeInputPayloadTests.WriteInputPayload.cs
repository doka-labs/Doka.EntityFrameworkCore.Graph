namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeInputPayloadTests
{
    /// <summary>Preserves exact native facets and values while detaching caller and replay buffers.</summary>
    /// <param name="caseId">The serializable identity of the accepted native value variant.</param>
    [Theory]
    [MemberData(nameof(Values))]
    public void WriteInputPayload_Payload_RoundtripsEveryAcceptedKindWithoutModelServices(
        NativeValueCase caseId
    )
    {
        // Arrange
        var value = CreateNativeValue(caseId);
        var expected = value is byte[] binary
            ? binary.ToArray()
            : value;

        var parameter = Parameter(
            value is byte[] bytes
                ? bytes.ToArray()
                : value);

        var captured = MySqlGraphNativeParameter.CaptureNative(parameter);

        if (parameter.Value is byte[] original)
        {
            Array.Fill(original, (byte)99);
        }

        // Act
        var payload = captured.WriteInputPayload(MaximumBytes);
        var carrier = new byte[payload.Length + 7];
        Array.Fill(carrier, (byte)127);
        payload.CopyTo(carrier, 3);
        var restored = MySqlGraphNativeParameter.ReadInputPayload(
            carrier.AsSpan(3, payload.Length),
            MaximumBytes);

        Array.Fill(payload, (byte)0);
        Array.Fill(carrier, (byte)0);
        var replay = restored.CreateNativeParameter();

        // Assert
        Assert.Equal(parameter.ParameterName, replay.ParameterName);
        Assert.Equal(parameter.DbType, replay.DbType);
        Assert.Equal(parameter.MySqlDbType, replay.MySqlDbType);
        Assert.Equal(parameter.Direction, replay.Direction);
        Assert.Equal(parameter.IsNullable, replay.IsNullable);
        Assert.Equal(parameter.Size, replay.Size);
        Assert.Equal(parameter.Precision, replay.Precision);
        Assert.Equal(parameter.Scale, replay.Scale);
        AssertExactValue(expected, replay.Value);
        Assert.True(captured.Matches(replay));
    }

    /// <summary>Keeps each actual driver type, direction and nullability without value inference.</summary>
    /// <param name="nativeType">The independently selected actual driver type.</param>
    [Theory]
    [InlineData(MySqlDbType.UInt64)]
    [InlineData(MySqlDbType.VarBinary)]
    [InlineData(MySqlDbType.VarString)]
    public void WriteInputPayload_Payload_RestoresActualNativeFacetsWithoutValueInference(
        MySqlDbType nativeType
    )
    {
        // Arrange
        var parameter = Parameter(DBNull.Value);
        parameter.MySqlDbType = nativeType;
        parameter.Direction = ParameterDirection.InputOutput;
        parameter.IsNullable = false;
        parameter.Size = 317;
        var captured = MySqlGraphNativeParameter.CaptureNative(parameter);

        // Act
        var payload = captured.WriteInputPayload(MaximumBytes);
        var restored = MySqlGraphNativeParameter.ReadInputPayload(payload, MaximumBytes);
        var replay = restored.CreateNativeParameter();

        // Assert
        Assert.Equal(parameter.DbType, replay.DbType);
        Assert.Equal(nativeType, replay.MySqlDbType);
        Assert.Equal(ParameterDirection.InputOutput, replay.Direction);
        Assert.False(replay.IsNullable);
        Assert.Equal(317, replay.Size);
        Assert.True(captured.Matches(replay));
    }

    /// <summary>Preserves the full driver Size facet independently of the bounded payload allocation.</summary>
    [Theory]
    [InlineData(-1)]
    [InlineData(int.MinValue)]
    [InlineData(int.MaxValue)]
    public void WriteInputPayload_Payload_PreservesEveryDriverSizeFacet(
        int size
    )
    {
        // Arrange
        var parameter = Parameter("bounded input");
        parameter.Size = size;
        var captured = MySqlGraphNativeParameter.CaptureNative(parameter);

        // Act
        var payload = captured.WriteInputPayload(MaximumBytes);
        var restored = MySqlGraphNativeParameter.ReadInputPayload(payload, MaximumBytes);
        var replay = restored.CreateNativeParameter();

        // Assert
        Assert.Equal(size, replay.Size);
        Assert.Equal("bounded input", replay.Value);
        Assert.True(captured.Matches(replay));
    }

    /// <summary>A payload exactly fitting the caller's finite bound remains accepted.</summary>
    [Fact]
    public void WriteInputPayload_Payload_AcceptsItsExactBufferBound()
    {
        // Arrange
        var captured = Capture(new byte[128]);
        var payload = captured.WriteInputPayload(MaximumBytes);

        // Act
        var exact = captured.WriteInputPayload(payload.Length);

        // Assert
        Assert.Equal(payload.Length, exact.Length);
    }
}
