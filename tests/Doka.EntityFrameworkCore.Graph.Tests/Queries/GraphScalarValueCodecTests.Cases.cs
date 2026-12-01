namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Defines serializable identities and exact runtime payloads for the roundtrip theories.</summary>
public sealed partial class GraphScalarValueCodecTests
{
    /// <summary>Identifies the closed payload cases without serializing their runtime representations.</summary>
    public enum ScalarCase
    {
        /// <summary>A null scalar.</summary>
        Null,

        /// <summary>The true Boolean value.</summary>
        Boolean,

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

        /// <summary>The signed 64-bit maximum.</summary>
        Int64Maximum,

        /// <summary>The unsigned 64-bit maximum.</summary>
        UInt64Maximum,

        /// <summary>The decimal minimum.</summary>
        DecimalMinimum,

        /// <summary>The decimal maximum.</summary>
        DecimalMaximum,

        /// <summary>A decimal value with scale 28.</summary>
        DecimalSmallestScale,

        /// <summary>The single-precision minimum.</summary>
        SingleMinimum,

        /// <summary>A single-precision NaN with retained payload bits.</summary>
        SingleNaNPayload,

        /// <summary>The double-precision maximum.</summary>
        DoubleMaximum,

        /// <summary>A double-precision NaN with retained payload bits.</summary>
        DoubleNaNPayload,

        /// <summary>Text containing a null code unit, non-ASCII text, a surrogate pair and escaping.</summary>
        UnicodeText,

        /// <summary>An unpaired high-surrogate character.</summary>
        UnpairedSurrogate,

        /// <summary>A fixed GUID value.</summary>
        GuidValue,

        /// <summary>A fresh binary payload spanning signed-byte boundaries.</summary>
        Binary,

        /// <summary>A UTC timestamp with submicrosecond ticks.</summary>
        UtcDateTime,

        /// <summary>A local timestamp with submicrosecond ticks.</summary>
        LocalDateTime,

        /// <summary>A timestamp with an explicit positive offset.</summary>
        OffsetDateTime,

        /// <summary>The maximum calendar date.</summary>
        DateMaximum,

        /// <summary>The maximum clock time.</summary>
        TimeMaximum,

        /// <summary>The minimum elapsed duration.</summary>
        DurationMinimum,
    }

    /// <summary>Enumerates the original payload cases in their established order.</summary>
    public static IEnumerable<TheoryDataRow<ScalarCase>> Scalars()
    {
        yield return new TheoryDataRow<ScalarCase>(ScalarCase.Null);
        yield return new TheoryDataRow<ScalarCase>(ScalarCase.Boolean);
        yield return new TheoryDataRow<ScalarCase>(ScalarCase.SByteMinimum);
        yield return new TheoryDataRow<ScalarCase>(ScalarCase.ByteMaximum);
        yield return new TheoryDataRow<ScalarCase>(ScalarCase.Int16Minimum);
        yield return new TheoryDataRow<ScalarCase>(ScalarCase.UInt16Maximum);
        yield return new TheoryDataRow<ScalarCase>(ScalarCase.Int32Minimum);
        yield return new TheoryDataRow<ScalarCase>(ScalarCase.UInt32Maximum);
        yield return new TheoryDataRow<ScalarCase>(ScalarCase.Int64Minimum);
        yield return new TheoryDataRow<ScalarCase>(ScalarCase.Int64Maximum);
        yield return new TheoryDataRow<ScalarCase>(ScalarCase.UInt64Maximum);
        yield return new TheoryDataRow<ScalarCase>(ScalarCase.DecimalMinimum);
        yield return new TheoryDataRow<ScalarCase>(ScalarCase.DecimalMaximum);
        yield return new TheoryDataRow<ScalarCase>(ScalarCase.DecimalSmallestScale);
        yield return new TheoryDataRow<ScalarCase>(ScalarCase.SingleMinimum);
        yield return new TheoryDataRow<ScalarCase>(ScalarCase.SingleNaNPayload);
        yield return new TheoryDataRow<ScalarCase>(ScalarCase.DoubleMaximum);
        yield return new TheoryDataRow<ScalarCase>(ScalarCase.DoubleNaNPayload);
        yield return new TheoryDataRow<ScalarCase>(ScalarCase.UnicodeText);
        yield return new TheoryDataRow<ScalarCase>(ScalarCase.UnpairedSurrogate);
        yield return new TheoryDataRow<ScalarCase>(ScalarCase.GuidValue);
        yield return new TheoryDataRow<ScalarCase>(ScalarCase.Binary);
        yield return new TheoryDataRow<ScalarCase>(ScalarCase.UtcDateTime);
        yield return new TheoryDataRow<ScalarCase>(ScalarCase.LocalDateTime);
        yield return new TheoryDataRow<ScalarCase>(ScalarCase.OffsetDateTime);
        yield return new TheoryDataRow<ScalarCase>(ScalarCase.DateMaximum);
        yield return new TheoryDataRow<ScalarCase>(ScalarCase.TimeMaximum);
        yield return new TheoryDataRow<ScalarCase>(ScalarCase.DurationMinimum);
    }

    private static object? CreateScalarValue(
        ScalarCase caseId
    ) => caseId switch
    {
        // WHY: Explicit object arms preserve each original CLR box instead of promoting numeric switch values.
        ScalarCase.Null => null,
        ScalarCase.Boolean => true,
        ScalarCase.SByteMinimum => sbyte.MinValue,
        ScalarCase.ByteMaximum => byte.MaxValue,
        ScalarCase.Int16Minimum => short.MinValue,
        ScalarCase.UInt16Maximum => ushort.MaxValue,
        ScalarCase.Int32Minimum => int.MinValue,
        ScalarCase.UInt32Maximum => uint.MaxValue,
        ScalarCase.Int64Minimum => long.MinValue,
        ScalarCase.Int64Maximum => long.MaxValue,
        ScalarCase.UInt64Maximum => ulong.MaxValue,
        ScalarCase.DecimalMinimum => decimal.MinValue,
        ScalarCase.DecimalMaximum => decimal.MaxValue,
        ScalarCase.DecimalSmallestScale => 0.0000000000000000000000000001m,
        ScalarCase.SingleMinimum => float.MinValue,
        ScalarCase.SingleNaNPayload => BitConverter.Int32BitsToSingle(unchecked((int)0xffc01234)),
        ScalarCase.DoubleMaximum => double.MaxValue,
        ScalarCase.DoubleNaNPayload => BitConverter.Int64BitsToDouble(unchecked((long)0xfff8000012345678)),
        ScalarCase.UnicodeText => "\0\u03bb" + (char)0xD83D + (char)0xDE80 + "\\\"",
        ScalarCase.UnpairedSurrogate => (char)0xD800,
        ScalarCase.GuidValue => Guid.Parse("00112233-4455-6677-8899-aabbccddeeff"),
        ScalarCase.Binary => (byte[])[0, 1, 127, 128, 255],
        ScalarCase.UtcDateTime => new DateTime(638000000000000007, DateTimeKind.Utc),
        ScalarCase.LocalDateTime => new DateTime(638000000000000007, DateTimeKind.Local),
        ScalarCase.OffsetDateTime => new DateTimeOffset(638000000000000007, TimeSpan.FromMinutes(345)),
        ScalarCase.DateMaximum => DateOnly.MaxValue,
        ScalarCase.TimeMaximum => TimeOnly.MaxValue,
        ScalarCase.DurationMinimum => TimeSpan.MinValue,
        _ => throw new ArgumentOutOfRangeException(nameof(caseId)),
    };
}
