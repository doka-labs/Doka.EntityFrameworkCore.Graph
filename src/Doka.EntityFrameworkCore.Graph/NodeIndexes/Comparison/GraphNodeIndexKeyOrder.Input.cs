namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphNodeIndexKeyOrder
{
    // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them as
    // object.
    /// <summary>Captures the native parameter representation before either storage form compares an operand.</summary>
    internal static void NormalizeInput(
        GraphKeyDescriptor key,
        object?[] values,
        string providerName
    )
    {
        ValidateInput(key, values, providerName);

        // WHY: Normalize the selected converter's provider value, then reconstruct its model value once per
        // operand. Stored values and SQL parameters must share a clock quantum without rejecting ordinary UtcNow.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < values.Length; index++)
        {
            if (values[index] is not { } value)
            {
                continue;
            }

            var component = key.Components[index];
            var converter = component.Converter;
            var native = converter is null
                ? value
                : converter.ConvertToProvider(value);

            if (native is null)
            {
                continue;
            }

            var normalized = NormalizeNativeClock(native, component.NativeMapping?.StoreTypeNameBase, providerName);

            if (!native.Equals(normalized))
            {
                values[index] = converter is null
                    ? normalized
                    : converter.ConvertFromProvider(normalized);
            }
        }
    }

    // WHY: A mapped column value carries the CLR type of its EF Core property; EF Core and ADO.NET exchange it as
    // object.
    private static object NormalizeNativeClock(
        object value,
        string? storeType,
        string providerName
    )
    {
        var postgres = providerName is "Npgsql.EntityFrameworkCore.PostgreSQL";
        var mysql = providerName is "Doka.EntityFrameworkCore.MySql";
        var time = string.Equals(storeType, "time", StringComparison.OrdinalIgnoreCase)
            || string.Equals(storeType, "time without time zone", StringComparison.OrdinalIgnoreCase);

        // WHY: Both drivers encode time-of-day and signed durations in microseconds. Npgsql's interval day
        // part is already an exact multiple of ten ticks, so truncating the complete duration is equivalent.
        return value switch
        {
            DateTime clock => NormalizeClock(clock, storeType, providerName),
            DateTimeOffset clock when postgres && IsPostgresTimestamp(storeType) => NormalizeOffsetClock(
                clock,
                storeType,
                providerName),
            TimeOnly clock when (postgres || mysql) && time => new TimeOnly(clock.Ticks / 10 * 10),
            TimeSpan duration when ((postgres || mysql) && time)
                || (postgres && string.Equals(storeType, "interval", StringComparison.OrdinalIgnoreCase)) =>
                TimeSpan.FromTicks(duration.Ticks / 10 * 10),
            _ => value,
        };
    }

    private static DateTimeOffset NormalizeOffsetClock(
        DateTimeOffset value,
        string? storeType,
        string providerName
    )
    {
        // WHY: Npgsql's timestamp DateTimeOffset converter requires an explicit zero offset. Do not silently
        // accept a process operand that the database path cannot transport, or impose this rule on other stores.
        if (value.Offset != TimeSpan.Zero)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.InvalidRequest,
                "The selected PostgreSQL timestamp mapping requires a zero-offset sort operand.");
        }

        return new DateTimeOffset(NormalizeClock(value.UtcDateTime, storeType, providerName));
    }

    private static bool IsPostgresTimestamp(
        string? storeType
    ) => storeType?.StartsWith("timestamp", StringComparison.OrdinalIgnoreCase) is true
        || string.Equals(storeType, "timestamptz", StringComparison.OrdinalIgnoreCase);

    private static DateTime NormalizeClock(
        DateTime value,
        string? storeType,
        string providerName
    )
    {
        var ticks = value.Ticks;

        if (providerName is "Doka.EntityFrameworkCore.MySql"
            && (string.Equals(storeType, "datetime", StringComparison.OrdinalIgnoreCase)
                || string.Equals(storeType, "timestamp", StringComparison.OrdinalIgnoreCase)))
        {
            // WHY: MySqlConnector's text binder emits six fractional digits; its binary WriteDateTime uses
            // fractional ticks / 10. Parameter transport, rather than the destination column's precision, wins.
            ticks -= ticks % 10;
        }
        else if (providerName is "Npgsql.EntityFrameworkCore.PostgreSQL"
            && IsPostgresTimestamp(storeType))
        {
            // WHY: Npgsql PgTimestamp.Encode divides signed ticks since 2000 by ten, truncating toward zero.
            // Before that epoch this rounds toward the next microsecond, unlike flooring positive CLR ticks.
            // Preserve the driver's default infinity sentinels; its explicit opt-out uses the finite codec.
            var infinity = !AppContext.TryGetSwitch("Npgsql.DisableDateTimeInfinityConversions", out var disabled)
                || !disabled;

            if (!infinity
                || (ticks != DateTime.MinValue.Ticks && ticks != DateTime.MaxValue.Ticks))
            {
                const long postgresEpochTicks = 630822816000000000L;
                ticks = (ticks - postgresEpochTicks) / 10 * 10 + postgresEpochTicks;
            }
        }

        return new DateTime(ticks, value.Kind);
    }

    // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them as
    // object.
    /// <summary>Checks captured operands using their selected converter's native representation.</summary>
    private static void ValidateInput(
        GraphKeyDescriptor key,
        object?[] values,
        string providerName
    )
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(values);

        if (values.Length != key.Components.Count)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.InvalidRequest,
                "An ordered index operand does not contain its complete declared component shape.");
        }

        if (providerName is not "Microsoft.EntityFrameworkCore.Sqlite")
        {
            return;
        }

        // WHY: SQLite's numeric binder rejects NaN, while explicit converters can make the same CLR value
        // representable as text or another native scalar. Valid nullable nulls bypass converters just as EF does.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < values.Length; index++)
        {
            if (values[index] is not { } value)
            {
                continue;
            }

            var native = key.Components[index].Converter is { } converter
                ? converter.ConvertToProvider(value)
                : value;

            if (native is double.NaN or float.NaN)
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.InvalidRequest,
                    "The selected SQLite numeric mapping cannot transport a NaN sort operand.");
            }
        }
    }

    /// <summary>Reports closed native ordering restrictions independently from managed collation emulation.</summary>
    internal static GraphSupport InspectNative(
        GraphKeyDescriptor key,
        string providerName
    )
    {
        ArgumentNullException.ThrowIfNull(key);

        // WHY: EF SQLite 10 chooses ordering support from the selected converter's provider type.
        // Its exact decimal collation supports decimal; unconverted offset clocks, durations and UInt64 do not.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < key.Components.Count; index++)
        {
            var component = key.Components[index];
            var type = component.Converter?.ProviderClrType ?? component.NativeMapping?.ClrType ?? component.ClrType;
            type = Nullable.GetUnderlyingType(type) ?? type;

            if (providerName is "Microsoft.EntityFrameworkCore.Sqlite"
                && (type == typeof(DateTimeOffset) || type == typeof(TimeSpan) || type == typeof(ulong)))
            {
                return new GraphSupport(
                    GraphSupportStatus.Unsupported,
                    [new GraphSupportRequirement("NodeIndexNativeProviderTypeOrderingUnsupported")]);
            }

            if (!IsIdentityScalar(type))
            {
                return new GraphSupport(
                    GraphSupportStatus.Undetermined,
                    [new GraphSupportRequirement("NodeIndexNativeOrderingQualificationRequired")]);
            }
        }

        return GraphSupport.Supported;
    }
}
