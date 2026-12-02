namespace Doka.EntityFrameworkCore.Graph;

// WHY: This type exchanges mapped column values, which carry the CLR types of different EF Core properties; EF Core and
// ADO.NET accept them only as object.
/// <summary>Owns the closed scalar wire values shared by positions and optimistic tokens.</summary>
internal static class GraphScalarValueCodec
{
    private static readonly UTF8Encoding s_strictUtf8 = new(false, true);

    internal static string TypeTag(
        Type type
    )
    {
        type = Nullable.GetUnderlyingType(type) ?? type;

        return NumericTag(type)
            ?? TextTag(type)
            ?? TemporalTag(type)
            ?? throw new FormatException("The value type is outside the closed graph scalar contract.");
    }

    private static string? NumericTag(
        Type type
    )
    {
        if (type == typeof(bool))
        {
            return "bool";
        }

        if (type == typeof(sbyte))
        {
            return "i8";
        }

        if (type == typeof(byte))
        {
            return "u8";
        }

        if (type == typeof(short))
        {
            return "i16";
        }

        if (type == typeof(ushort))
        {
            return "u16";
        }

        if (type == typeof(int))
        {
            return "i32";
        }

        if (type == typeof(uint))
        {
            return "u32";
        }

        if (type == typeof(long))
        {
            return "i64";
        }

        if (type == typeof(ulong))
        {
            return "u64";
        }

        if (type == typeof(decimal))
        {
            return "decimal";
        }

        if (type == typeof(float))
        {
            return "f32";
        }

        if (type == typeof(double))
        {
            return "f64";
        }

        return null;
    }

    private static string? TextTag(
        Type type
    )
    {
        if (type == typeof(string))
        {
            return "string";
        }

        if (type == typeof(char))
        {
            return "char";
        }

        if (type == typeof(Guid))
        {
            return "guid";
        }

        if (type == typeof(byte[]))
        {
            return "bytes";
        }

        return null;
    }

    private static string? TemporalTag(
        Type type
    )
    {
        if (type == typeof(DateTime))
        {
            return "datetime";
        }

        if (type == typeof(DateTimeOffset))
        {
            return "datetimeoffset";
        }

        if (type == typeof(DateOnly))
        {
            return "date";
        }

        if (type == typeof(TimeOnly))
        {
            return "time";
        }

        if (type == typeof(TimeSpan))
        {
            return "duration";
        }

        return null;
    }

    internal static object? Clone(
        object? value
    )
    {
        if (value is null)
        {
            return null;
        }

        _ = TypeTag(value.GetType());

        return value is byte[] bytes
            ? bytes.ToArray()
            : value;
    }

    internal static void Write(
        Utf8JsonWriter writer,
        object? value
    )
    {
        writer.WriteStartArray();
        writer.WriteStringValue(
            value is null
                ? "null"
                : TypeTag(value.GetType()));

        switch (value)
        {
            case null:
                writer.WriteNullValue();
                break;
            case byte[] bytes:
                writer.WriteBase64StringValue(bytes);
                break;
            case string text:
                try
                {
                    _ = s_strictUtf8.GetByteCount(text);
                }
                catch (EncoderFallbackException exception)
                {
                    throw new FormatException("A graph string must contain valid UTF-16.", exception);
                }

                writer.WriteStringValue(text);
                break;
            case char character:
                writer.WriteStringValue(((int)character).ToString(CultureInfo.InvariantCulture));
                break;
            case bool boolean:
                writer.WriteBooleanValue(boolean);
                break;
            case Guid guid:
                writer.WriteStringValue(guid.ToString("D"));
                break;
            case float single:
                writer.WriteStringValue(
                    BitConverter
                        .SingleToInt32Bits(single)
                        .ToString(CultureInfo.InvariantCulture));

                break;
            case double number:
                writer.WriteStringValue(
                    BitConverter
                        .DoubleToInt64Bits(number)
                        .ToString(CultureInfo.InvariantCulture));

                break;
            case DateTime dateTime:
                writer.WriteStringValue(FormattableString.Invariant($"{dateTime.Ticks}/{(int)dateTime.Kind}"));
                break;
            case DateTimeOffset offset:
                writer.WriteStringValue(FormattableString.Invariant($"{offset.Ticks}/{offset.Offset.Ticks}"));
                break;
            case DateOnly date:
                writer.WriteStringValue(date.DayNumber.ToString(CultureInfo.InvariantCulture));
                break;
            case TimeOnly time:
                writer.WriteStringValue(time.Ticks.ToString(CultureInfo.InvariantCulture));
                break;
            case TimeSpan duration:
                writer.WriteStringValue(duration.Ticks.ToString(CultureInfo.InvariantCulture));
                break;
            case IFormattable formattable:
                writer.WriteStringValue(formattable.ToString(null, CultureInfo.InvariantCulture));
                break;
            default:
                throw new FormatException("The value is outside the closed graph scalar contract.");
        }

        writer.WriteEndArray();
    }

    internal static object? Read(
        JsonElement element,
        Type expectedType
    ) => RequireType(Read(element), expectedType);

    internal static object? RequireType(
        object? value,
        Type expectedType
    )
    {
        var scalar = Nullable.GetUnderlyingType(expectedType) ?? expectedType;

        if (value is null)
        {
            if (expectedType.IsValueType
                && Nullable.GetUnderlyingType(expectedType) is null)
            {
                throw new FormatException("A non-nullable graph component cannot contain null.");
            }

            return null;
        }

        if (value.GetType() != scalar)
        {
            throw new FormatException("The scalar tag does not match the declared graph component.");
        }

        return value;
    }

    internal static object? Read(
        JsonElement element
    )
    {
        try
        {
            if (element.ValueKind != JsonValueKind.Array
                || element.GetArrayLength() != 2)
            {
                throw new FormatException("A graph scalar must have exactly a tag and a value.");
            }

            var tag = element[0]
                .GetString();

            var payload = element[1];

            // WHY: Decode these three payload shapes before accessing text; each guard returns its exact CLR kind.
            // ReSharper disable once ConvertIfStatementToSwitchStatement
            if (tag == "null")
            {
                return payload.ValueKind == JsonValueKind.Null
                    ? null
                    : throw new FormatException("The null scalar has a non-null payload.");
            }

            if (tag == "bool")
            {
                return payload.GetBoolean();
            }

            if (tag == "bytes")
            {
                return payload.GetBytesFromBase64();
            }

            var text = payload.GetString() ?? throw new FormatException("A scalar payload is missing.");
            const NumberStyles integer = NumberStyles.AllowLeadingSign;
            var invariant = CultureInfo.InvariantCulture;

            return tag switch
            {
                "i8" => sbyte.Parse(text, integer, invariant),
                "u8" => byte.Parse(text, integer, invariant),
                "i16" => short.Parse(text, integer, invariant),
                "u16" => ushort.Parse(text, integer, invariant),
                "i32" => int.Parse(text, integer, invariant),
                "u32" => uint.Parse(text, integer, invariant),
                "i64" => long.Parse(text, integer, invariant),
                "u64" => ulong.Parse(text, integer, invariant),
                "decimal" => decimal.Parse(text, integer | NumberStyles.AllowDecimalPoint, invariant),
                "f32" => BitConverter.Int32BitsToSingle(int.Parse(text, integer, invariant)),
                "f64" => BitConverter.Int64BitsToDouble(long.Parse(text, integer, invariant)),
                "string" => text,
                "char" => (char)ushort.Parse(text, integer, invariant),
                "guid" => Guid.ParseExact(text, "D"),
                "datetime" => ReadDateTime(text),
                "datetimeoffset" => ReadOffset(text),
                "date" => DateOnly.FromDayNumber(int.Parse(text, integer, invariant)),
                "time" => new TimeOnly(long.Parse(text, integer, invariant)),
                "duration" => TimeSpan.FromTicks(long.Parse(text, integer, invariant)),
                _ => throw new FormatException("The graph scalar tag is unknown."),
            };
        }
        catch (Exception exception) when (exception is InvalidOperationException
            or ArgumentException
            or OverflowException)
        {
            throw new FormatException("The graph scalar value is malformed or outside its declared range.", exception);
        }
    }

    private static DateTime ReadDateTime(
        string text
    )
    {
        var parts = text.Split('/');

        if (parts.Length != 2)
        {
            throw new FormatException("The date-time component is malformed.");
        }

        var ticks = long.Parse(parts[0], CultureInfo.InvariantCulture);
        var kind = int.Parse(parts[1], CultureInfo.InvariantCulture);

        if (kind is < 0 or > 2)
        {
            throw new FormatException("The date-time kind is unknown.");
        }

        return new DateTime(ticks, (DateTimeKind)kind);
    }

    private static DateTimeOffset ReadOffset(
        string text
    )
    {
        var parts = text.Split('/');

        if (parts.Length != 2)
        {
            throw new FormatException("The date-time offset component is malformed.");
        }

        return new DateTimeOffset(
            long.Parse(parts[0], CultureInfo.InvariantCulture),
            TimeSpan.FromTicks(long.Parse(parts[1], CultureInfo.InvariantCulture)));
    }
}
