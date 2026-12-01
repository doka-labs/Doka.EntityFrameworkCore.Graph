namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: This type exchanges mapped column values, which carry the CLR types of different EF Core properties; EF Core and
// ADO.NET accept them only as object.
/// <summary>Seals one bound native read input independently of Host comparison semantics.</summary>
internal readonly partial struct MySqlGraphNativeParameter
{
    private const int InputPayloadHeaderLength = 40;
    private const int InputPayloadMagic = 0x50494B44;
    private const int InputPayloadVersion = 1;
    private readonly string _name;
    private readonly DbType _type;
    private readonly MySqlDbType _nativeType;
    private readonly ParameterDirection _direction;
    private readonly bool _nullable;
    private readonly int _size;
    private readonly byte _precision;
    private readonly byte _scale;
    private readonly object? _value;

    /// <summary>Captures parameter facets and a detached provider-value snapshot using its actual mapping.</summary>
    internal MySqlGraphNativeParameter(
        MySqlParameter parameter,
        RelationalTypeMapping mapping
    ) : this(parameter, Snapshot(mapping, parameter.Value)) { }

    private MySqlGraphNativeParameter(
        MySqlParameter parameter,
        object? snapshot
    )
    {
        _name = parameter.ParameterName;
        _type = parameter.DbType;
        _nativeType = parameter.MySqlDbType;
        _direction = parameter.Direction;
        _nullable = parameter.IsNullable;
        _size = parameter.Size;
        _precision = parameter.Precision;
        _scale = parameter.Scale;
        _value = snapshot;
    }

    /// <summary>Captures exact driver facets and mutable native bytes without consulting a Host comparer.</summary>
    internal static MySqlGraphNativeParameter CaptureNative(
        MySqlParameter parameter
    ) => new(
        parameter,
        SnapshotNative(parameter.Value));

    /// <summary>Recreates the captured native input with an independently owned binary value.</summary>
    internal MySqlParameter CreateNativeParameter() => CreateParameter(_name, SnapshotNative(_value));

    private MySqlGraphNativeParameter(
        MySqlGraphNativeParameter original,
        RelationalTypeMapping mapping
    )
    {
        _name = original._name;
        _type = original._type;
        _nativeType = original._nativeType;
        _direction = original._direction;
        _nullable = original._nullable;
        _size = original._size;
        _precision = original._precision;
        _scale = original._scale;
        _value = Snapshot(mapping, original._value);

        if (!SameValue(original._value, _value))
        {
            throw new GraphMutationRejectedException(
                GraphMutationRejectionReason.StateInvariantViolation,
                "The retained native prefix snapshot changed its successful provider representation.");
        }
    }

    /// <summary>Matches the captured parameter name using the driver-independent ordinal contract.</summary>
    internal bool HasName(
        string name
    ) => StringComparer.Ordinal.Equals(_name, name);

    /// <summary>Retains a replay recipe bound to this same mapped parameter without granting row authority.</summary>
    internal object RetainValue(
        RelationalTypeMapping mapping
    ) => new ReplayValue(
        new MySqlGraphNativeParameter(this, mapping),
        mapping);

    /// <summary>Replays a bound client input, including NULL, without granting native row authority.</summary>
    internal object RetainInputValue() => new InputReplayValue(new MySqlGraphNativeParameter(this));

    private MySqlParameter CreateParameter(
        RelationalTypeMapping mapping,
        string name
    ) => CreateParameter(name, Snapshot(mapping, _value));

    private MySqlParameter CreateNativeParameter(
        string name
    ) => CreateParameter(name, SnapshotNative(_value));

    private MySqlGraphNativeParameter(
        MySqlGraphNativeParameter original
    )
    {
        _name = original._name;
        _type = original._type;
        _nativeType = original._nativeType;
        _direction = original._direction;
        _nullable = original._nullable;
        _size = original._size;
        _precision = original._precision;
        _scale = original._scale;
        _value = SnapshotNative(original._value);
    }

    private PointReplayValue Point()
    {
        if (_value is null or DBNull)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.UnsupportedCombination,
                "A complete physical point cannot bind a native NULL prefix coordinate.");
        }

        return new PointReplayValue(new MySqlGraphNativeParameter(this));
    }

    private MySqlParameter CreateParameter(
        string name,
        object? snapshot
    )
    {
        var parameter = new MySqlParameter
        {
            ParameterName = _name,
            DbType = _type,
            MySqlDbType = _nativeType,
            Direction = _direction,
            IsNullable = _nullable,
            Size = _size,
            Precision = _precision,
            Scale = _scale,
            Value = snapshot,
        };

        if (!Matches(parameter))
        {
            throw new GraphMutationRejectedException(
                GraphMutationRejectionReason.StateInvariantViolation,
                "The retained native prefix cannot reproduce its exact successful input facets.");
        }

        parameter.ParameterName = name;

        return parameter;
    }

    /// <summary>Reports the closed scalar domain supported by exact native snapshots and bounded payloads.</summary>
    internal static bool Supports(
        object? value
    ) => value is null
        or DBNull
        or string
        or byte[]
        or bool
        or char
        or sbyte
        or byte
        or short
        or ushort
        or int
        or uint
        or long
        or ulong
        or float
        or double
        or decimal
        or Guid
        or DateTime
        or DateTimeOffset
        or DateOnly
        or TimeOnly
        or TimeSpan;
}
