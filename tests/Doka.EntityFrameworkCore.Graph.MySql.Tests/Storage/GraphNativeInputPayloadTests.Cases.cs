namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Defines serializable identities and exact runtime payloads for the roundtrip theories.</summary>
public sealed partial class GraphNativeInputPayloadTests
{
    /// <summary>Identifies the closed payload cases without serializing their runtime representations.</summary>
    public enum NativeValueCase
    {
        /// <summary>A null native input.</summary>
        Null,

        /// <summary>The canonical database-null value.</summary>
        DatabaseNull,

        /// <summary>Empty text.</summary>
        EmptyText,

        /// <summary>Text containing unpaired surrogates, a surrogate pair and a null code unit.</summary>
        MalformedUnicodeText,

        /// <summary>The canonical empty binary payload.</summary>
        EmptyBinary,

        /// <summary>A fresh binary payload spanning signed-byte boundaries.</summary>
        Binary,

        /// <summary>The false Boolean value.</summary>
        False,

        /// <summary>The true Boolean value.</summary>
        True,

        /// <summary>An unpaired high-surrogate character.</summary>
        UnpairedSurrogate,

        /// <summary>The signed byte minimum.</summary>
        SByteMinimum,

        /// <summary>The unsigned byte maximum.</summary>
        ByteMaximum,

        /// <summary>The signed 16-bit minimum.</summary>
        Int16Minimum,

        /// <summary>The unsigned 16-bit maximum.</summary>
        UInt16Maximum,

        /// <summary>The signed 32-bit minimum.</summary>
        Int32Minimum,

        /// <summary>The unsigned 32-bit maximum.</summary>
        UInt32Maximum,

        /// <summary>The signed 64-bit minimum.</summary>
        Int64Minimum,

        /// <summary>The unsigned 64-bit maximum.</summary>
        UInt64Maximum,

        /// <summary>A single-precision NaN with retained payload bits.</summary>
        SingleNaNPayload,

        /// <summary>A single-precision negative zero.</summary>
        SingleNegativeZero,

        /// <summary>The smallest positive single-precision value.</summary>
        SingleEpsilon,

        /// <summary>A double-precision NaN with retained payload bits.</summary>
        DoubleNaNPayload,

        /// <summary>A double-precision negative zero.</summary>
        DoubleNegativeZero,

        /// <summary>The smallest positive double-precision value.</summary>
        DoubleEpsilon,

        /// <summary>A negative decimal zero retaining scale 28.</summary>
        DecimalNegativeZero,

        /// <summary>The decimal maximum.</summary>
        DecimalMaximum,

        /// <summary>A fixed GUID value.</summary>
        GuidValue,

        /// <summary>A timestamp with unspecified kind.</summary>
        UnspecifiedDateTime,

        /// <summary>A UTC timestamp.</summary>
        UtcDateTime,

        /// <summary>A local timestamp.</summary>
        LocalDateTime,

        /// <summary>A timestamp with an explicit negative offset.</summary>
        OffsetDateTime,

        /// <summary>The maximum calendar date.</summary>
        DateMaximum,

        /// <summary>The maximum clock time.</summary>
        TimeMaximum,

        /// <summary>The minimum elapsed duration.</summary>
        DurationMinimum,
    }

    /// <summary>Gets the original payload cases in their established order.</summary>
    public static TheoryData<NativeValueCase> Values =>
    [
        NativeValueCase.Null,
        NativeValueCase.DatabaseNull,
        NativeValueCase.EmptyText,
        NativeValueCase.MalformedUnicodeText,
        NativeValueCase.EmptyBinary,
        NativeValueCase.Binary,
        NativeValueCase.False,
        NativeValueCase.True,
        NativeValueCase.UnpairedSurrogate,
        NativeValueCase.SByteMinimum,
        NativeValueCase.ByteMaximum,
        NativeValueCase.Int16Minimum,
        NativeValueCase.UInt16Maximum,
        NativeValueCase.Int32Minimum,
        NativeValueCase.UInt32Maximum,
        NativeValueCase.Int64Minimum,
        NativeValueCase.UInt64Maximum,
        NativeValueCase.SingleNaNPayload,
        NativeValueCase.SingleNegativeZero,
        NativeValueCase.SingleEpsilon,
        NativeValueCase.DoubleNaNPayload,
        NativeValueCase.DoubleNegativeZero,
        NativeValueCase.DoubleEpsilon,
        NativeValueCase.DecimalNegativeZero,
        NativeValueCase.DecimalMaximum,
        NativeValueCase.GuidValue,
        NativeValueCase.UnspecifiedDateTime,
        NativeValueCase.UtcDateTime,
        NativeValueCase.LocalDateTime,
        NativeValueCase.OffsetDateTime,
        NativeValueCase.DateMaximum,
        NativeValueCase.TimeMaximum,
        NativeValueCase.DurationMinimum,
    ];

    private static object? CreateNativeValue(
        NativeValueCase caseId
    ) => caseId switch
    {
        // WHY: Explicit object arms preserve each original CLR box instead of promoting numeric switch values.
        NativeValueCase.Null => null,
        NativeValueCase.DatabaseNull => DBNull.Value,
        NativeValueCase.EmptyText => string.Empty,
        NativeValueCase.MalformedUnicodeText => "A"
            + (char)0xD800
            + "B"
            + (char)0xDC00
            + "C"
            + (char)0xD83D
            + (char)0xDE00
            + "\0",
        NativeValueCase.EmptyBinary => Array.Empty<byte>(),
        NativeValueCase.Binary => (byte[])[0, 1, 128, 255],
        NativeValueCase.False => false,
        NativeValueCase.True => true,
        NativeValueCase.UnpairedSurrogate => (char)0xD800,
        NativeValueCase.SByteMinimum => sbyte.MinValue,
        NativeValueCase.ByteMaximum => byte.MaxValue,
        NativeValueCase.Int16Minimum => short.MinValue,
        NativeValueCase.UInt16Maximum => ushort.MaxValue,
        NativeValueCase.Int32Minimum => int.MinValue,
        NativeValueCase.UInt32Maximum => uint.MaxValue,
        NativeValueCase.Int64Minimum => long.MinValue,
        NativeValueCase.UInt64Maximum => ulong.MaxValue,
        NativeValueCase.SingleNaNPayload => BitConverter.Int32BitsToSingle(unchecked((int)0xFFC12345)),
        NativeValueCase.SingleNegativeZero => BitConverter.Int32BitsToSingle(unchecked((int)0x80000000)),
        NativeValueCase.SingleEpsilon => float.Epsilon,
        NativeValueCase.DoubleNaNPayload => BitConverter.Int64BitsToDouble(unchecked((long)0xFFF8123456789ABC)),
        NativeValueCase.DoubleNegativeZero => BitConverter.Int64BitsToDouble(long.MinValue),
        NativeValueCase.DoubleEpsilon => double.Epsilon,
        NativeValueCase.DecimalNegativeZero => new decimal(0, 0, 0, true, 28),
        NativeValueCase.DecimalMaximum => decimal.MaxValue,
        NativeValueCase.GuidValue => Guid.Parse("01234567-89ab-cdef-0123-456789abcdef"),
        NativeValueCase.UnspecifiedDateTime => new DateTime(638000000000000000L, DateTimeKind.Unspecified),
        NativeValueCase.UtcDateTime => new DateTime(638000000000000000L, DateTimeKind.Utc),
        NativeValueCase.LocalDateTime => new DateTime(638000000000000000L, DateTimeKind.Local),
        NativeValueCase.OffsetDateTime => new DateTimeOffset(638000000000000000L, TimeSpan.FromMinutes(-330)),
        NativeValueCase.DateMaximum => DateOnly.MaxValue,
        NativeValueCase.TimeMaximum => TimeOnly.MaxValue,
        NativeValueCase.DurationMinimum => TimeSpan.MinValue,
        _ => throw new ArgumentOutOfRangeException(nameof(caseId)),
    };
}
