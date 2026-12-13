namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: Key components of one tuple carry different CLR types; EF Core and ADO.NET exchange them as object.
/// <summary>Identifies one native ordering of two complete key tuples by their exact values.</summary>
internal sealed class MySqlGraphNativeKeyComparison : IEquatable<MySqlGraphNativeKeyComparison>
{
    private readonly int _hash;
    private readonly GraphKeyDescriptor _key;
    private readonly object?[] _left;
    private readonly object?[] _right;

    public MySqlGraphNativeKeyComparison(
        GraphKeyDescriptor key,
        IReadOnlyList<object?> left,
        IReadOnlyList<object?> right
    )
    {
        _key = key;
        _left = Copy(left);
        _right = Copy(right);
        var hash = new HashCode();
        hash.Add(RuntimeHelpers.GetHashCode(key));
        Hash(ref hash, _left);
        Hash(ref hash, _right);
        _hash = hash.ToHashCode();
    }

    public bool Equals(
        MySqlGraphNativeKeyComparison? other
    ) => other is not null
        && ReferenceEquals(_key, other._key)
        && Same(_left, other._left)
        && Same(_right, other._right);

    public override bool Equals(
        object? obj
    ) => obj is MySqlGraphNativeKeyComparison other && Equals(other);

    public override int GetHashCode() => _hash;

    private static object?[] Copy(
        IReadOnlyList<object?> values
    )
    {
        var copy = new object?[values.Count];

        for (var index = 0; index < copy.Length; index++)
        {
            copy[index] = values[index] is byte[] binary
                ? binary.ToArray()
                : values[index];
        }

        return copy;
    }

    private static void Hash(
        ref HashCode hash,
        object?[] values
    )
    {
        // WHY: Keep ordered index access to hash the components in their key order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < values.Length; index++)
        {
            hash.Add(
                values[index] is byte[] binary
                    ? binary.Length
                    : values[index]
                        ?.GetHashCode()
                    ?? 0);
        }
    }

    private static bool Same(
        object?[] first,
        object?[] second
    )
    {
        if (first.Length != second.Length)
        {
            return false;
        }

        for (var index = 0; index < first.Length; index++)
        {
            var left = first[index];
            var right = second[index];

            // WHY: Only identical representations reuse a native result; values that the collation merely treats as
            // equal still get their own native comparison.
            var same = (left, right) switch
            {
                (null, null) => true,
                (byte[] binary, byte[] other) => binary
                    .AsSpan()
                    .SequenceEqual(other),
                (not null, not null) => left.GetType() == right.GetType() && left.Equals(right),
                _ => false,
            };

            if (!same)
            {
                return false;
            }
        }

        return true;
    }
}
