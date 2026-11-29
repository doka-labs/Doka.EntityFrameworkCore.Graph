namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphNodeIndexKeyOrder
{
    private static int Scalar<T>(
        T left,
        T right
    ) => Math.Sign(Comparer<T>.Default.Compare(left, right));

    private static int Binary(
        byte[] left,
        byte[] right
    ) => Math.Sign(
        left
            .AsSpan()
            .SequenceCompareTo(right));

    private static int OrdinalText(
        string left,
        string right
    ) => Math.Sign(string.CompareOrdinal(left, right));

    private static int CanonicalGuid(
        Guid left,
        Guid right
    ) => left.CompareTo(right);

    private static int SqlServerBinary(
        byte[] left,
        byte[] right
    )
    {
        // WHY: SqlBinary comparison treats missing trailing bytes as zero, unlike ordinary BLOB byte order.
        var first = left
            .AsSpan()
            .TrimEnd((byte)0);

        var second = right
            .AsSpan()
            .TrimEnd((byte)0);

        return Math.Sign(first.SequenceCompareTo(second));
    }

    private static int SqlServerGuid(
        Guid left,
        Guid right
    )
    {
        Span<byte> first = stackalloc byte[16];
        Span<byte> second = stackalloc byte[16];
        left.TryWriteBytes(first);
        right.TryWriteBytes(second);
        ReadOnlySpan<int> significance = [10, 11, 12, 13, 14, 15, 8, 9, 6, 7, 4, 5, 0, 1, 2, 3];

        // WHY: SQL Server uniqueidentifier follows SqlGuid byte significance, not CLR Guid field order.
        foreach (var offset in significance)
        {
            var comparison = first[offset]
                .CompareTo(second[offset]);

            if (comparison is not 0)
            {
                return Math.Sign(comparison);
            }
        }

        return 0;
    }

    private static int PostgreSqlFloatingPoint<T>(
        T left,
        T right
    )
    {
        var leftNaN = typeof(T) == typeof(float)
            ? float.IsNaN(Unsafe.As<T, float>(ref left))
            : double.IsNaN(Unsafe.As<T, double>(ref left));

        var rightNaN = typeof(T) == typeof(float)
            ? float.IsNaN(Unsafe.As<T, float>(ref right))
            : double.IsNaN(Unsafe.As<T, double>(ref right));

        // WHY: PostgreSQL places NaN above infinity; CLR floating-point CompareTo places it below finite values.
        return (leftNaN, rightNaN) switch
        {
            (true, true) => 0,
            (true, false) => 1,
            (false, true) => -1,
            _ => Scalar(left, right),
        };
    }

    private static int SqliteText(
        string left,
        string right,
        GraphNodeIndexOrderKind kind
    )
    {
        var first = left.AsSpan();
        var second = right.AsSpan();

        if (kind is GraphNodeIndexOrderKind.SqliteRightTrim)
        {
            first = first.TrimEnd(' ');
            second = second.TrimEnd(' ');
        }

        if (kind is GraphNodeIndexOrderKind.SqliteBinaryUtf16LittleEndian
            or GraphNodeIndexOrderKind.SqliteBinaryUtf16BigEndian)
        {
            return Utf16(first, second, kind is GraphNodeIndexOrderKind.SqliteBinaryUtf16LittleEndian);
        }

        var firstRunes = first.EnumerateRunes();
        var secondRunes = second.EnumerateRunes();

        while (true)
        {
            var hasFirst = firstRunes.MoveNext();
            var hasSecond = secondRunes.MoveNext();

            if (!hasFirst
                || !hasSecond)
            {
                return hasFirst.CompareTo(hasSecond);
            }

            var firstValue = firstRunes.Current.Value;
            var secondValue = secondRunes.Current.Value;

            if (kind is GraphNodeIndexOrderKind.SqliteNoCase)
            {
                // WHY: SQLite NOCASE folds ASCII only and stops at NUL before comparing complete byte lengths.
                if (firstValue is 0
                    && secondValue is 0)
                {
                    return Math.Sign(Encoding.UTF8.GetByteCount(first) - Encoding.UTF8.GetByteCount(second));
                }

                firstValue = firstValue is >= 'A' and <= 'Z'
                    ? firstValue + ('a' - 'A')
                    : firstValue;

                secondValue = secondValue is >= 'A' and <= 'Z'
                    ? secondValue + ('a' - 'A')
                    : secondValue;
            }

            // WHY: UTF-8 byte order equals Unicode scalar order, including supplementary characters.
            if (firstValue != secondValue)
            {
                return firstValue.CompareTo(secondValue);
            }
        }
    }

    private static int Utf16(
        ReadOnlySpan<char> left,
        ReadOnlySpan<char> right,
        bool littleEndian
    )
    {
        var length = Math.Min(left.Length, right.Length);

        // WHY: BINARY compares encoded bytes; UTF-16LE byte significance differs from UTF-16 ordinal order.
        for (var index = 0; index < length; index++)
        {
            var first = Utf16Unit(left, index);
            var second = Utf16Unit(right, index);
            var comparison = littleEndian
                ? (first & 0xff).CompareTo(second & 0xff)
                : (first >> 8).CompareTo(second >> 8);

            if (comparison is not 0)
            {
                return comparison;
            }

            comparison = littleEndian
                ? (first >> 8).CompareTo(second >> 8)
                : (first & 0xff).CompareTo(second & 0xff);

            if (comparison is not 0)
            {
                return comparison;
            }
        }

        return left.Length.CompareTo(right.Length);
    }

    private static char Utf16Unit(
        ReadOnlySpan<char> value,
        int index
    )
    {
        var unit = value[index];

        // WHY: Microsoft.Data.Sqlite encodes malformed UTF-16 using replacement characters before SQLite sees it.
        return unit switch
        {
            _ when char.IsHighSurrogate(unit) => index + 1 < value.Length
                && char.IsLowSurrogate(value[index + 1])
                    ? unit
                    : '\uFFFD',
            _ when char.IsLowSurrogate(unit) => index > 0
                && char.IsHighSurrogate(value[index - 1])
                    ? unit
                    : '\uFFFD',
            _ => unit,
        };
    }
}
