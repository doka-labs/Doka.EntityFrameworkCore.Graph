namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Exercises the finite data-only native input format independently of producer authority.</summary>
public sealed partial class GraphNativeInputPayloadTests
{
    private const int MaximumBytes = 4096;

    /// <summary>Gets individually executed corrupt payload headers, lengths, tags and primitive values.</summary>
    public static TheoryData<byte[]> MalformedPayloads
    {
        get
        {
            var payload = Capture(123L)
                .WriteInputPayload(MaximumBytes);

            List<byte[]> malformed = [];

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
        ParameterName = "@input" + (char)0xD800,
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

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class SnapshotValue
    {
        public byte[] Value { get; set; } = [];
    }
}
