namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Exercises the finite data-only native input format independently of producer authority.</summary>
public sealed class GraphNativeInputPayloadTests
{
    private const int MaximumBytes = 4096;

    /// <summary>Gets every accepted native value kind and bit-sensitive or code-unit-sensitive variants.</summary>
    public static TheoryData<object?> Values => new()
    {
        (object?)null,
        DBNull.Value,
        string.Empty,
        "A\uD800B\uDC00C\uD83D\uDE00\0",
        Array.Empty<byte>(),
        new byte[] { 0, 1, 128, 255 },
        false,
        true,
        '\uD800',
        sbyte.MinValue,
        byte.MaxValue,
        short.MinValue,
        ushort.MaxValue,
        int.MinValue,
        uint.MaxValue,
        long.MinValue,
        ulong.MaxValue,
        BitConverter.Int32BitsToSingle(unchecked((int)0xFFC12345)),
        BitConverter.Int32BitsToSingle(unchecked((int)0x80000000)),
        float.Epsilon,
        BitConverter.Int64BitsToDouble(unchecked((long)0xFFF8123456789ABC)),
        BitConverter.Int64BitsToDouble(long.MinValue),
        double.Epsilon,
        new decimal(0, 0, 0, true, 28),
        decimal.MaxValue,
        Guid.Parse("01234567-89ab-cdef-0123-456789abcdef"),
        new DateTime(638000000000000000L, DateTimeKind.Unspecified),
        new DateTime(638000000000000000L, DateTimeKind.Utc),
        new DateTime(638000000000000000L, DateTimeKind.Local),
        new DateTimeOffset(638000000000000000L, TimeSpan.FromMinutes(-330)),
        DateOnly.MaxValue,
        TimeOnly.MaxValue,
        TimeSpan.MinValue,
    };

    /// <summary>Gets individually executed corrupt payload headers, lengths, tags and primitive values.</summary>
    public static TheoryData<byte[]> MalformedPayloads
    {
        get
        {
            var payload = Capture(123L)
                .WriteInputPayload(MaximumBytes);

            var malformed = new List<byte[]>();

            foreach (var offset in new[]
                {
                    0,
                    4,
                    8,
                    12,
                    16,
                    20,
                    32,
                    36,
                })
            {
                var changed = payload.ToArray();
                PutInt32(changed, offset, int.MaxValue);
                malformed.Add(changed);
            }

            foreach (var offset in new[] { 32, 36 })
            {
                var changed = payload.ToArray();
                PutInt32(changed, offset, -1);
                malformed.Add(changed);
            }

            var invalidNullable = payload.ToArray();
            invalidNullable[28] = 2;
            malformed.Add(invalidNullable);
            var invalidKind = payload.ToArray();
            invalidKind[31] = byte.MaxValue;
            malformed.Add(invalidKind);
            var incoherentTypes = payload.ToArray();
            PutInt32(incoherentTypes, 12, (int)DbType.Int32);
            malformed.Add(incoherentTypes);
            var trailing = new byte[payload.Length + 1];
            payload.CopyTo(trailing, 0);
            PutInt32(trailing, 8, trailing.Length);
            PutInt32(trailing, 36, 9);
            malformed.Add(trailing);
            malformed.Add(ChangeValueWord(true, 2));
            malformed.Add(ChangeValueWord((byte)1, 256));
            malformed.Add(ChangeValueWord('a', 65536));
            malformed.Add(ChangeValueWord(1F, 1L << 32));
            malformed.Add(ChangeValueWord(DateOnly.MinValue, -1));
            malformed.Add(ChangeValueWord(TimeOnly.MinValue, TimeSpan.TicksPerDay));
            malformed.Add(ChangeValueWord(DateTime.MinValue, -1));
            var invalidKindDate = Capture(DateTime.UtcNow)
                .WriteInputPayload(MaximumBytes);

            PutWord(invalidKindDate, ValueOffset(invalidKindDate) + 8, 3);
            malformed.Add(invalidKindDate);
            var invalidOffset = Capture(DateTimeOffset.UtcNow)
                .WriteInputPayload(MaximumBytes);

            PutWord(invalidOffset, ValueOffset(invalidOffset) + 8, TimeSpan.TicksPerDay);
            malformed.Add(invalidOffset);
            var invalidDecimal = Capture(1M)
                .WriteInputPayload(MaximumBytes);

            PutInt32(invalidDecimal, ValueOffset(invalidDecimal) + 12, 1);
            malformed.Add(invalidDecimal);
            var oddText = Capture("a")
                .WriteInputPayload(MaximumBytes);

            Array.Resize(ref oddText, oddText.Length - 1);
            PutInt32(oddText, 8, oddText.Length);
            PutInt32(oddText, 36, 1);
            malformed.Add(oddText);

            var cases = new TheoryData<byte[]>();

            // WHY: Each prepared corruption becomes an independent case in its original adversarial order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < malformed.Count; index++)
            {
                cases.Add(malformed[index]);
            }

            return cases;
        }
    }

    /// <summary>Gets every truncated length of the fixed valid integer payload.</summary>
    public static TheoryData<int> TruncatedLengths
    {
        get
        {
            var payload = Capture(123L)
                .WriteInputPayload(MaximumBytes);

            var cases = new TheoryData<int>();

            // WHY: Every shorter prefix is a distinct finite malformed input.
            for (var length = 0; length < payload.Length; length++)
            {
                cases.Add(length);
            }

            return cases;
        }
    }

    /// <summary>Preserves exact native facets and values while detaching caller and replay buffers.</summary>
    [Theory]
    [MemberData(nameof(Values))]
    public void PayloadRoundtripsEveryAcceptedKindWithoutModelServices(
        object? value
    )
    {
        // Arrange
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

    /// <summary>Replaying one parameter cannot mutate the retained input used by another replay.</summary>
    /// <param name="value">The accepted native value variant.</param>
    [Theory]
    [MemberData(nameof(Values))]
    public void ReplayedPayloadCannotMutateItsRetainedInput(
        object? value
    )
    {
        // Arrange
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

    /// <summary>A retained native input can be replayed with the explicitly requested parameter name.</summary>
    /// <param name="value">The accepted native value variant.</param>
    [Theory]
    [MemberData(nameof(Values))]
    public void RetainedInputReplaysWithItsRequestedName(
        object? value
    )
    {
        // Arrange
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

    /// <summary>Keeps each actual driver type, direction and nullability without value inference.</summary>
    /// <param name="nativeType">The independently selected actual driver type.</param>
    [Theory]
    [InlineData(MySqlDbType.UInt64)]
    [InlineData(MySqlDbType.VarBinary)]
    [InlineData(MySqlDbType.VarString)]
    public void PayloadRestoresActualNativeFacetsWithoutValueInference(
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
    public void PayloadPreservesEveryDriverSizeFacet(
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

    /// <summary>Rejects each corrupt header or representation before native replay.</summary>
    /// <param name="payload">One independently prepared malformed payload.</param>
    [Theory]
    [MemberData(nameof(MalformedPayloads))]
    public void MalformedPayloadIsRejectedBeforeReplay(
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
    public void TruncatedPayloadIsRejectedBeforeReplay(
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
    public void InvalidPayloadContractRejectsBeforeReplay(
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

    /// <summary>A payload exactly fitting the caller's finite bound remains accepted.</summary>
    [Fact]
    public void PayloadAcceptsItsExactBufferBound()
    {
        // Arrange
        var captured = Capture(new byte[128]);
        var payload = captured.WriteInputPayload(MaximumBytes);

        // Act
        var exact = captured.WriteInputPayload(payload.Length);

        // Assert
        Assert.Equal(payload.Length, exact.Length);
    }

    /// <summary>Clones an ordinary mapped binary value independently of subsequent Host mutations.</summary>
    [Fact]
    public void MappedSnapshotDetachesOrdinaryBinaryInput()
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
    public void MappedSnapshotPreservesSealedReplayAndDetachesItsBinaryValue()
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
    public void MappedSnapshotRejectsReplayFromAnotherMappingInstance()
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

    private static IProperty MappedProperty(
        RelationalTypeMapping mapping
    )
    {
        var model = new ModelBuilder();
        var property = model
            .Entity<SnapshotValue>()
            .Property(row => row.Value)
            .Metadata;

        property.SetTypeMapping(mapping);

        return (IProperty)property;
    }

    private static MySqlParameter Parameter(
        object? value
    ) => new()
    {
        ParameterName = "@input\uD800",
        MySqlDbType = MySqlDbType.VarString,
        Direction = ParameterDirection.Input,
        IsNullable = true,
        Size = 12345,
        Precision = 28,
        Scale = 7,
        Value = value,
    };

    private static MySqlGraphNativeParameter Capture(
        object? value
    ) => MySqlGraphNativeParameter.CaptureNative(Parameter(value));

    private static byte[] ChangeValueWord(
        object value,
        long word
    )
    {
        var payload = Capture(value)
            .WriteInputPayload(MaximumBytes);

        PutWord(payload, ValueOffset(payload), word);

        return payload;
    }

    private static int ValueOffset(
        byte[] payload
    ) => 40
        + BinaryPrimitives.ReadInt32LittleEndian(payload.AsSpan(32)) * 2;

    private static void PutInt32(
        byte[] payload,
        int offset,
        int value
    ) => BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(offset), value);

    private static void PutWord(
        byte[] payload,
        int offset,
        long value
    ) => BinaryPrimitives.WriteInt64LittleEndian(payload.AsSpan(offset), value);

    private static void AssertExactValue(
        object? expected,
        object? actual
    )
    {
        Assert.Equal(expected?.GetType(), actual?.GetType());

        switch (expected)
        {
            case byte[] binary:
                Assert.True(
                    binary
                        .AsSpan()
                        .SequenceEqual(Assert.IsType<byte[]>(actual)));

                break;
            case float number:
                Assert.Equal(BitConverter.SingleToInt32Bits(number), BitConverter.SingleToInt32Bits((float)actual!));

                break;
            case double number:
                Assert.Equal(BitConverter.DoubleToInt64Bits(number), BitConverter.DoubleToInt64Bits((double)actual!));

                break;
            case decimal number:
                Assert.Equal(decimal.GetBits(number), decimal.GetBits((decimal)actual!));

                break;
            case DateTime date:
                Assert.Equal((date.Ticks, date.Kind), (((DateTime)actual!).Ticks, ((DateTime)actual).Kind));

                break;
            case DateTimeOffset date:
                Assert.Equal(
                    (date.Ticks, date.Offset),
                    (((DateTimeOffset)actual!).Ticks, ((DateTimeOffset)actual).Offset));

                break;
            default:
                Assert.Equal(expected, actual);

                break;
        }
    }

    private sealed class SnapshotValue
    {
        public byte[] Value { get; set; } = [];
    }
}
