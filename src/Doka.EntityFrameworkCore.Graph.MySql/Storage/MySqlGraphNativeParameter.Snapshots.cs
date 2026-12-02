namespace Doka.EntityFrameworkCore.Graph.MySql;

internal readonly partial struct MySqlGraphNativeParameter
{
    /// <summary>Detaches mutable native bytes; immutable driver scalar values retain their representation.</summary>
    internal static object? SnapshotNative(
        object? value
    ) => value is byte[]
        ? GraphHostProofValueSnapshots.Snapshot(NativeBinarySnapshot.Comparer, value)
        : value;

    /// <summary>Detaches mapped input while preserving sealed replay values and their mapping authority.</summary>
    internal static object? SnapshotMappedValue(
        IProperty property,
        object? value
    ) => TrySnapshotReplay(value, property.GetRelationalTypeMapping(), out var replay)
        ? replay
        : MySqlGraphProjection.Snapshot(property, value);

    /// <summary>Compares exact native scalar representation, including binary, floating-point and date
    /// facets.</summary>
    internal static bool SameNativeValue(
        object? expected,
        object? actual
    ) => SameValue(expected, actual);

    private static class NativeBinarySnapshot
    {
        internal static readonly ValueComparer Comparer =
            ValueComparer.CreateDefault<byte[]>(true);
    }

    /// <summary>Uses the mapped provider comparer while independently owning a mutable binary snapshot.</summary>
    internal static object? Snapshot(
        RelationalTypeMapping mapping,
        object? value
    ) => value is null or DBNull
        ? value
        : GraphHostProofValueSnapshots.Snapshot(mapping.ProviderValueComparer, value);

    /// <summary>Requires unchanged captured driver facets and exact native value representation.</summary>
    internal bool Matches(
        DbParameter actual
    ) => actual is MySqlParameter native
        && StringComparer.Ordinal.Equals(_name, native.ParameterName)
        && _type == native.DbType
        && _nativeType == native.MySqlDbType
        && _direction == native.Direction
        && _nullable == native.IsNullable
        && _size == native.Size
        && _precision == native.Precision
        && _scale == native.Scale
        && SameValue(_value, native.Value);

    private static bool SameValue(
        object? expected,
        object? actual
    )
    {
        if (expected is null
            || actual is null)
        {
            return expected is null && actual is null;
        }

        if (expected.GetType() != actual.GetType())
        {
            return false;
        }

        return expected switch
        {
            string text => StringComparer.Ordinal.Equals(text, (string)actual),
            byte[] binary => binary
                .AsSpan()
                .SequenceEqual((byte[])actual),
            DateTime date => date.Ticks == ((DateTime)actual).Ticks && date.Kind == ((DateTime)actual).Kind,
            DateTimeOffset date => date.Ticks == ((DateTimeOffset)actual).Ticks
                && date.Offset == ((DateTimeOffset)actual).Offset,
            float number => BitConverter.SingleToInt32Bits(number)
                == BitConverter.SingleToInt32Bits((float)actual),
            double number => BitConverter.DoubleToInt64Bits(number)
                == BitConverter.DoubleToInt64Bits((double)actual),
            decimal number => SameDecimal(number, (decimal)actual),
            _ => Supports(expected) && Equals(expected, actual),
        };
    }

    private static bool SameDecimal(
        decimal expected,
        decimal actual
    )
    {
        Span<int> left = stackalloc int[4];
        Span<int> right = stackalloc int[4];
        decimal.GetBits(expected, left);
        decimal.GetBits(actual, right);

        return left.SequenceEqual(right);
    }
}
