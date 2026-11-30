namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: This type exchanges mapped column values, which carry the CLR types of different EF Core properties; EF Core and
// ADO.NET accept them only as object.
/// <summary>Seals one bound native read input independently of Host comparison semantics.</summary>
internal readonly struct MySqlGraphNativeParameter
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

    /// <summary>Writes only captured native input data within the caller's reserved spool-buffer bound.</summary>
    /// <remarks>The bytes confer no row, source, parent, operation or lease authority.</remarks>
    internal byte[] WriteInputPayload(
        int maximumBytes
    )
    {
        RequirePayloadBound(maximumBytes);

        if (_name is null
            || !Supports(_value))
        {
            throw InvalidInputPayload();
        }

        var kind = PayloadKind(_value);
        var valueLength = _value switch
        {
            string text => (long)text.Length * 2,
            byte[] bytes => bytes.LongLength,
            _ => PayloadFixedLength(kind),
        };

        var length = InputPayloadHeaderLength + (long)_name.Length * 2 + valueLength;

        if (length > maximumBytes)
        {
            throw InvalidInputPayload();
        }

        var payload = new byte[(int)length];
        WritePayloadInt32(payload, 0, InputPayloadMagic);
        WritePayloadInt32(payload, 4, InputPayloadVersion);
        WritePayloadInt32(payload, 8, payload.Length);
        WritePayloadInt32(payload, 12, (int)_type);
        WritePayloadInt32(payload, 16, (int)_nativeType);
        WritePayloadInt32(payload, 20, (int)_direction);
        WritePayloadInt32(payload, 24, _size);
        payload[28] = _nullable
            ? (byte)1
            : (byte)0;

        payload[29] = _precision;
        payload[30] = _scale;
        payload[31] = kind;
        WritePayloadInt32(payload, 32, _name.Length);
        WritePayloadInt32(payload, 36, (int)valueLength);
        var nameBytes = _name.Length * 2;
        WritePayloadText(payload.AsSpan(InputPayloadHeaderLength, nameBytes), _name);
        WritePayloadValue(payload.AsSpan(InputPayloadHeaderLength + nameBytes), _value);

        return payload;
    }

    /// <summary>Restores bounded native input data without restoring any producer or permission receipt.</summary>
    /// <remarks>The caller validates its actual owned spool row and lease before using this recipe.</remarks>
    internal static MySqlGraphNativeParameter ReadInputPayload(
        ReadOnlySpan<byte> payload,
        int maximumBytes
    )
    {
        RequirePayloadBound(maximumBytes);

        if (payload.Length < InputPayloadHeaderLength
            || payload.Length > maximumBytes
            || ReadPayloadInt32(payload, 0) != InputPayloadMagic
            || ReadPayloadInt32(payload, 4) != InputPayloadVersion
            || ReadPayloadInt32(payload, 8) != payload.Length
            || payload[28] > 1)
        {
            throw InvalidInputPayload();
        }

        var nameLength = ReadPayloadInt32(payload, 32);
        var valueLength = ReadPayloadInt32(payload, 36);
        var kind = payload[31];
        var fixedLength = PayloadFixedLength(kind);

        if (nameLength < 0
            || valueLength < 0
            || InputPayloadHeaderLength + (long)nameLength * 2 + valueLength != payload.Length
            || (fixedLength >= 0 && valueLength != fixedLength)
            || (kind == 2 && valueLength % 2 != 0))
        {
            throw InvalidInputPayload();
        }

        var type = (DbType)ReadPayloadInt32(payload, 12);
        var nativeType = (MySqlDbType)ReadPayloadInt32(payload, 16);
        var direction = (ParameterDirection)ReadPayloadInt32(payload, 20);

        if (!Enum.IsDefined(type)
            || !Enum.IsDefined(nativeType)
            || !Enum.IsDefined(direction))
        {
            throw InvalidInputPayload();
        }

        try
        {
            var parameter = new MySqlParameter
            {
                DbType = type,
                MySqlDbType = nativeType,
                Direction = direction,
                IsNullable = payload[28] != 0,
                Size = ReadPayloadInt32(payload, 24),
                Precision = payload[29],
                Scale = payload[30],
            };

            // WHY: Validate driver facet coherence before allocating any variable-length restored value.
            if (parameter.DbType != type
                || parameter.MySqlDbType != nativeType
                || parameter.Direction != direction
                || parameter.IsNullable != (payload[28] != 0)
                || parameter.Size != ReadPayloadInt32(payload, 24)
                || parameter.Precision != payload[29]
                || parameter.Scale != payload[30])
            {
                throw InvalidInputPayload();
            }

            var nameBytes = nameLength * 2;
            var value = ReadPayloadValue(kind, payload[(InputPayloadHeaderLength + nameBytes)..]);
            parameter.ParameterName = ReadPayloadText(payload.Slice(InputPayloadHeaderLength, nameBytes));
            parameter.Value = value;

            return new MySqlGraphNativeParameter(parameter, value);
        }
        catch (Exception failure) when (failure is ArgumentException or OverflowException)
        {
            throw InvalidInputPayload();
        }
    }

    private static void RequirePayloadBound(
        int maximumBytes
    )
    {
        if (maximumBytes <= 0
            || maximumBytes > Array.MaxLength)
        {
            throw new ArgumentOutOfRangeException(nameof(maximumBytes));
        }
    }

    private static byte PayloadKind(
        object? value
    ) => value switch
    {
        null => 0,
        DBNull => 1,
        string => 2,
        byte[] => 3,
        bool => 4,
        char => 5,
        sbyte => 6,
        byte => 7,
        short => 8,
        ushort => 9,
        int => 10,
        uint => 11,
        long => 12,
        ulong => 13,
        float => 14,
        double => 15,
        decimal => 16,
        Guid => 17,
        DateTime => 18,
        DateTimeOffset => 19,
        DateOnly => 20,
        TimeOnly => 21,
        TimeSpan => 22,
        _ => throw InvalidInputPayload(),
    };

    private static int PayloadFixedLength(
        byte kind
    ) => kind switch
    {
        0 or 1 => 0,
        2 or 3 => -1,
        <= 15 or >= 20 and <= 22 => 8,
        <= 19 => 16,
        _ => throw InvalidInputPayload(),
    };

    private static void WritePayloadValue(
        Span<byte> bytes,
        object? value
    )
    {
        switch (value)
        {
            case null or DBNull:
                return;
            case string text:
                WritePayloadText(bytes, text);

                return;
            case byte[] binary:
                binary
                    .AsSpan()
                    .CopyTo(bytes);

                return;
            case decimal number:
                Span<int> bits = stackalloc int[4];
                decimal.GetBits(number, bits);

                for (var index = 0; index < bits.Length; index++)
                {
                    WritePayloadInt32(bytes, index * 4, bits[index]);
                }

                return;
            case Guid guid:
                if (!guid.TryWriteBytes(bytes))
                {
                    throw InvalidInputPayload();
                }

                return;
            case DateTime date:
                WritePayloadWord(bytes, 0, date.Ticks);
                WritePayloadWord(bytes, 8, (long)date.Kind);

                return;
            case DateTimeOffset date:
                WritePayloadWord(bytes, 0, date.Ticks);
                WritePayloadWord(bytes, 8, date.Offset.Ticks);

                return;
        }

        var word = value switch
        {
            bool boolean => boolean
                ? 1L
                : 0L,
            char character => character,
            sbyte number => number,
            byte number => number,
            short number => number,
            ushort number => number,
            int number => number,
            uint number => number,
            long number => number,
            ulong number => unchecked((long)number),
            float number => unchecked((uint)BitConverter.SingleToInt32Bits(number)),
            double number => BitConverter.DoubleToInt64Bits(number),
            DateOnly date => date.DayNumber,
            TimeOnly time => time.Ticks,
            TimeSpan time => time.Ticks,
            _ => throw InvalidInputPayload(),
        };

        WritePayloadWord(bytes, 0, word);
    }

    private static object? ReadPayloadValue(
        byte kind,
        ReadOnlySpan<byte> bytes
    )
    {
        // WHY: Keep early decoder guards before shared word decoding; shape and lengths were already validated.
        // ReSharper disable once ConvertIfStatementToSwitchStatement
        if (kind <= 3)
        {
            return kind switch
            {
                0 => null,
                1 => DBNull.Value,
                2 => ReadPayloadText(bytes),
                3 => bytes.ToArray(),
                _ => throw InvalidInputPayload(),
            };
        }

        // WHY: Keep the two exceptional decoders as early returns before the shared word-decoding path.
        if (kind == 16)
        {
            return new decimal(
                new[]
                {
                    ReadPayloadInt32(bytes, 0),
                    ReadPayloadInt32(bytes, 4),
                    ReadPayloadInt32(bytes, 8),
                    ReadPayloadInt32(bytes, 12),
                });
        }

        if (kind == 17)
        {
            return new Guid(bytes);
        }

        var word = ReadPayloadWord(bytes, 0);

        return kind switch
        {
            4 when word is 0 or 1 => word != 0,
            5 => checked((char)word),
            6 => checked((sbyte)word),
            7 => checked((byte)word),
            8 => checked((short)word),
            9 => checked((ushort)word),
            10 => checked((int)word),
            11 => checked((uint)word),
            12 => word,
            13 => unchecked((ulong)word),
            14 => BitConverter.Int32BitsToSingle(unchecked((int)checked((uint)word))),
            15 => BitConverter.Int64BitsToDouble(word),
            18 => new DateTime(word, checked((DateTimeKind)ReadPayloadWord(bytes, 8))),
            19 => new DateTimeOffset(word, new TimeSpan(ReadPayloadWord(bytes, 8))),
            20 => DateOnly.FromDayNumber(checked((int)word)),
            21 => new TimeOnly(word),
            22 => new TimeSpan(word),
            _ => throw InvalidInputPayload(),
        };
    }

    private static void WritePayloadText(
        Span<byte> bytes,
        string text
    )
    {
        for (var index = 0; index < text.Length; index++)
        {
            bytes[index * 2] = unchecked((byte)text[index]);
            bytes[index * 2 + 1] = (byte)(text[index] >> 8);
        }
    }

    private static string ReadPayloadText(
        ReadOnlySpan<byte> bytes
    )
    {
        if (BitConverter.IsLittleEndian)
        {
            return new string(MemoryMarshal.Cast<byte, char>(bytes));
        }

        var characters = new char[bytes.Length / 2];

        for (var index = 0; index < characters.Length; index++)
        {
            characters[index] = (char)(bytes[index * 2] | (bytes[index * 2 + 1] << 8));
        }

        return new string(characters);
    }

    private static void WritePayloadInt32(
        Span<byte> bytes,
        int offset,
        int value
    ) => BinaryPrimitives.WriteInt32LittleEndian(bytes[offset..], value);

    private static int ReadPayloadInt32(
        ReadOnlySpan<byte> bytes,
        int offset
    ) => BinaryPrimitives.ReadInt32LittleEndian(bytes[offset..]);

    private static void WritePayloadWord(
        Span<byte> bytes,
        int offset,
        long value
    ) => BinaryPrimitives.WriteInt64LittleEndian(bytes[offset..], value);

    private static long ReadPayloadWord(
        ReadOnlySpan<byte> bytes,
        int offset
    ) => BinaryPrimitives.ReadInt64LittleEndian(bytes[offset..]);

    private static GraphMutationRejectedException InvalidInputPayload() => new(
        GraphMutationRejectionReason.StateInvariantViolation,
        "The bounded native input payload has no valid exact data-only representation.");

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

    /// <summary>Recreates only a recognized sealed input recipe under the requested command parameter name.</summary>
    internal static MySqlParameter? ReplayParameter(
        object? value,
        string name
    ) => value switch
    {
        ReplayValue replay => replay.CreateParameter(name),
        PointReplayValue point => point.CreateParameter(name),
        InputReplayValue input => input.CreateParameter(name),
        _ => null,
    };

    /// <summary>Copies a completed prefix's nonnull bound input without Host snapshot or encoding.</summary>
    internal static object PointReplay(
        object? value,
        RelationalTypeMapping mapping
    ) => value is ReplayValue replay
        ? replay.Point(mapping)
        : throw new GraphQueryException(
            GraphQueryFailureReason.UnsupportedCombination,
            "The point prefix requires an actual captured nonnull bound native input.");

    /// <summary>Detaches only an actual sealed replay input without invoking its Host model comparer.</summary>
    internal static bool TrySnapshotReplay(
        object? value,
        RelationalTypeMapping mapping,
        out object? snapshot
    )
    {
        if (value is ReplayValue replay)
        {
            snapshot = replay.Snapshot(mapping);

            return true;
        }

        snapshot = null;

        return false;
    }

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

    private sealed class ReplayValue
    {
        private readonly RelationalTypeMapping _mapping;
        private readonly MySqlGraphNativeParameter _parameter;

        public ReplayValue(
            MySqlGraphNativeParameter parameter,
            RelationalTypeMapping mapping
        )
        {
            _parameter = parameter;
            _mapping = mapping;
        }

        internal MySqlParameter CreateParameter(
            string name
        ) => _parameter.CreateParameter(_mapping, name);

        internal ReplayValue Snapshot(

            // WHY: The caller presents its owner; the check rejects one that is not this instance's own.
            // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Local
            RelationalTypeMapping expected
        )
        {
            if (!ReferenceEquals(_mapping, expected))
            {
                throw new GraphMutationRejectedException(
                    GraphMutationRejectionReason.StateInvariantViolation,
                    "The native replay input belongs to another actual mapped parameter.");
            }

            return new ReplayValue(new MySqlGraphNativeParameter(_parameter, _mapping), _mapping);
        }

        internal PointReplayValue Point(

            // WHY: The caller presents its owner; the check rejects one that is not this instance's own.
            // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Local
            RelationalTypeMapping expected
        )
        {
            if (!ReferenceEquals(_mapping, expected))
            {
                throw new GraphMutationRejectedException(
                    GraphMutationRejectionReason.StateInvariantViolation,
                    "The point prefix belongs to another actual mapped native input.");
            }

            return _parameter.Point();
        }
    }

    private sealed class InputReplayValue
    {
        private readonly MySqlGraphNativeParameter _parameter;

        public InputReplayValue(
            MySqlGraphNativeParameter parameter
        )
        {
            _parameter = parameter;
        }

        internal MySqlParameter CreateParameter(
            string name
        ) => _parameter.CreateNativeParameter(name);
    }

    private sealed class PointReplayValue
    {
        private readonly MySqlGraphNativeParameter _parameter;

        public PointReplayValue(
            MySqlGraphNativeParameter parameter
        )
        {
            _parameter = parameter;
        }

        internal MySqlParameter CreateParameter(
            string name
        ) => _parameter.CreateNativeParameter(name);
    }
}
