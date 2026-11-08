namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Deduplicates genuine stored provider representatives within one owner and declared occurrence.</summary>
/// <remarks>This is not a comparer for user keys, arbitrary native aliases or independently captured values.</remarks>
internal sealed class MySqlGraphStoredRowIdentity : IEquatable<MySqlGraphStoredRowIdentity>
{
    private readonly int _occurrence;
    private readonly object _owner;
    private readonly object?[] _values;

    private MySqlGraphStoredRowIdentity(
        object owner,
        int occurrence,
        object?[] values
    )
    {
        _owner = owner;
        _occurrence = occurrence;
        _values = values;
    }

    public bool Equals(
        MySqlGraphStoredRowIdentity? other
    )
    {
        if (other is null
            || !ReferenceEquals(_owner, other._owner)
            || _occurrence != other._occurrence
            || _values.Length != other._values.Length)
        {
            return false;
        }

        // WHY: Equals keeps the existing first-match or first-failure exit while walking _values.
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < _values.Length; index++)
        {
            if (!ProviderEquals(_values[index], other._values[index]))
            {
                return false;
            }
        }

        return true;
    }

    internal static MySqlGraphStoredRowIdentity Create(
        object owner,
        int occurrence,
        GraphSourceDescriptor source,
        MySqlGraphWriteProtection.ProtectedRow row
    )
    {
        if (!ReferenceEquals(source, row.Source))
        {
            throw new InvalidOperationException("A stored representative requires its actual source occurrence.");
        }

        var locator = source.Metadata.FindPrimaryKey()!.Properties;
        var values = new object?[locator.Count];

        for (var index = 0; index < values.Length; index++)
        {
            var property = locator[index];
            var value = row.Value(property);
            values[index] = property.GetRelationalTypeMapping()
                .Converter is { } converter
                ? converter.ConvertToProvider(value)
                : value;
        }

        return new MySqlGraphStoredRowIdentity(owner, occurrence, values);
    }

    public override bool Equals(
        object? obj
    ) => obj is MySqlGraphStoredRowIdentity other && Equals(other);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(RuntimeHelpers.GetHashCode(_owner));
        hash.Add(_occurrence);

        foreach (var value in _values)
        {
            switch (value)
            {
                case string text:
                    hash.Add(text, StringComparer.Ordinal);
                    break;
                case byte[] bytes:
                    foreach (var byteValue in bytes)
                    {
                        hash.Add(byteValue);
                    }

                    break;
                case null:
                    hash.Add(0);
                    break;
                case byte
                    or sbyte
                    or short
                    or ushort
                    or int
                    or uint
                    or long
                    or ulong
                    or decimal
                    or Guid
                    or DateTime
                    or DateTimeOffset
                    or TimeSpan
                    or bool
                    or float
                    or double:
                    hash.Add(value);
                    break;
                default:
                    hash.Add(RuntimeHelpers.GetHashCode(value));
                    break;
            }
        }

        return hash.ToHashCode();
    }

    private static bool ProviderEquals(
        object? first,
        object? second
    ) => (first, second) switch
    {
        (null, null) => true,
        (string a, string b) => string.Equals(a, b, StringComparison.Ordinal),
        (byte[] a, byte[] b) => a
            .AsSpan()
            .SequenceEqual(b),
        (byte
            or sbyte
            or short
            or ushort
            or int
            or uint
            or long
            or ulong
            or decimal
            or Guid
            or DateTime
            or DateTimeOffset
            or TimeSpan
            or bool
            or float
            or double, not null) => first.Equals(second),
        _ => ReferenceEquals(first, second),
    };
}
