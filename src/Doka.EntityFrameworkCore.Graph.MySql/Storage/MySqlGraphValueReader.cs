namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Compiles native mapped scalar reads once without bypassing provider customization or converters.</summary>
internal static class MySqlGraphValueReader
{
    private static readonly ConditionalWeakTable<RelationalTypeMapping, Reader> s_readers = new();

    // WHY: A mapped column value carries the CLR type of its EF Core property; EF Core and ADO.NET exchange it as
    // object.
    /// <summary>Decodes a closed native coordinate into its declared converter input.</summary>
    internal static object? ProviderValue(
        IProperty property,
        object? value
    )
    {
        var mapping = property.GetRelationalTypeMapping();
        var wire = MySqlGraphDirectQuery.Wire(property)
            .Wire;

        if (value is null)
        {
            return null;
        }

        if (!wire.IsInstanceOfType(value))
        {
            throw InvalidWire();
        }

        var provider = mapping.Converter?.ProviderClrType ?? mapping.ClrType;
        provider = Nullable.GetUnderlyingType(provider) ?? provider;
        if (provider.IsInstanceOfType(value))
        {
            return GraphScalarValueCodec.Clone(value);
        }

        var store = MySqlGraphIdentityFacts.ScalarTypeNameBase(mapping);
        if (store is "tinyint"
            or "bool"
            or "boolean"
            or "smallint"
            or "mediumint"
            or "int"
            or "integer"
            or "bigint"
            or "year"
            or "bit")
        {
            return IntegerValue(value, provider);
        }

        if (provider == typeof(DateOnly)
            && store is "date"
            && value is DateTime date
            && date.TimeOfDay == TimeSpan.Zero)
        {
            return DateOnly.FromDateTime(date);
        }

        if (provider == typeof(TimeOnly)
            && store is "time"
            && value is TimeSpan { Ticks: >= 0 and < TimeSpan.TicksPerDay } time)
        {
            return TimeOnly.FromTimeSpan(time);
        }

        if (provider == typeof(char)
            && store is "char" or "varchar"
            && value is string { Length: 1 } text
            && !char.IsSurrogate(text[0]))
        {
            return text[0];
        }

        throw InvalidWire();
    }

    // WHY: A mapped column value carries the CLR type of its EF Core property; EF Core and ADO.NET exchange it as
    // object.
    /// <summary>Converts a native integer transport into its provider integer or boolean domain.</summary>
    private static object IntegerValue(
        object value,
        Type provider
    )
    {
        decimal integer = value switch
        {
            sbyte number => number,
            byte number => number,
            short number => number,
            ushort number => number,
            int number => number,
            uint number => number,
            long number => number,
            ulong number => number,
            _ => throw InvalidWire(),
        };

        try
        {
            return Type.GetTypeCode(provider) switch
            {
                TypeCode.SByte => checked((sbyte)integer),
                TypeCode.Byte => checked((byte)integer),
                TypeCode.Int16 => checked((short)integer),
                TypeCode.UInt16 => checked((ushort)integer),
                TypeCode.Int32 => checked((int)integer),
                TypeCode.UInt32 => checked((uint)integer),
                TypeCode.Int64 => checked((long)integer),
                TypeCode.UInt64 => checked((ulong)integer),
                TypeCode.Decimal => integer,
                TypeCode.Boolean when integer is 0 or 1 => integer == 1,

                // WHY: Boolean accepts only its guarded binary domain; other codes are not integer transports.
                TypeCode.Boolean
                    or TypeCode.Empty
                    or TypeCode.Object
                    or TypeCode.DBNull
                    or TypeCode.Char
                    or TypeCode.Single
                    or TypeCode.Double
                    or TypeCode.DateTime
                    or TypeCode.String => throw InvalidWire(),
                _ => throw InvalidWire(),
            };
        }
        catch (OverflowException)
        {
            throw InvalidWire();
        }
    }

    private static GraphQueryException InvalidWire() => new(
        GraphQueryFailureReason.InvalidRequest,
        "The transported native coordinate is outside its declared closed provider representation.");

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    /// <summary>Reads a mapped model value; DBNull is returned as null for the owning projection to validate.</summary>
    internal static object? ReadValue(
        DbDataReader reader,
        int ordinal,
        RelationalTypeMapping mapping
    ) => s_readers
        .GetValue(mapping, static value => new Reader(value))
        .Read(reader, ordinal);

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    /// <summary>Preserves the actual ordinary scalar shape's nullable getter and converter semantics.</summary>
    internal static object? ReadModel(
        DbDataReader reader,
        int ordinal,
        RelationalTypeMapping mapping,
        Type modelType,
        bool nullable
    ) => s_readers
        .GetValue(mapping, static value => new Reader(value))
        .ReadModel(reader, ordinal, modelType, nullable);

    private sealed class Reader
    {
        private readonly RelationalTypeMapping _mapping;

        private readonly Lock _modelGate = new();

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        private Func<DbDataReader, int, bool, bool, object?>? _readModel;

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        internal Reader(
            RelationalTypeMapping mapping
        )
        {
            _mapping = mapping;
            var reader = Expression.Parameter(typeof(DbDataReader), "reader");
            var ordinal = Expression.Parameter(typeof(int), "ordinal");
            var value = Value(mapping, reader, ordinal);
            var body = Expression.Condition(
                Expression.Call(reader, nameof(DbDataReader.IsDBNull), null, ordinal),
                Expression.Constant(null, typeof(object)),
                Expression.Convert(value, typeof(object)));

            Read = Expression
                .Lambda<Func<DbDataReader, int, object?>>(body, reader, ordinal)
                .Compile();
        }

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        internal Func<DbDataReader, int, object?> Read { get; }

        private static Expression Value(
            RelationalTypeMapping mapping,
            ParameterExpression reader,
            ParameterExpression ordinal
        )
        {
            var method = mapping.GetDataReaderMethod();
            var nativeReader = method.DeclaringType == typeof(DbDataReader)
                ? (Expression)reader
                : Expression.Convert(reader, method.DeclaringType!);

            Expression read = Expression.Call(nativeReader, method, ordinal);
            if ((mapping.Converter?.ProviderClrType ?? mapping.ClrType) == typeof(byte[])
                && MySqlGraphIdentityFacts.ScalarTypeNameBase(mapping) is "binary" or "varbinary"
                && mapping.Size == 16
                && method.ReturnType == typeof(byte[]))
            {
                var originalBinary = Expression.AndAlso(
                    Expression.TypeIs(reader, typeof(MySqlDataReader)),
                    Expression.Equal(
                        Expression.Call(reader, nameof(DbDataReader.GetFieldType), null, ordinal),
                        Expression.Constant(typeof(Guid))));

                read = Expression.Condition(
                    originalBinary,
                    Expression.Call(
                        typeof(MySqlGraphNativeBinaryCarrier),
                        nameof(MySqlGraphNativeBinaryCarrier.ReadProjection),
                        null,
                        reader,
                        ordinal),
                    read);
            }

            var value = mapping.CustomizeDataReaderExpression(read);

            if (mapping.Converter is { } converter)
            {
                value = new Replace(
                        converter.ConvertFromProviderExpression.Parameters[0],
                        Expression.Convert(value, converter.ProviderClrType))
                    .Visit(converter.ConvertFromProviderExpression.Body)!;
            }
            else if (value.Type != mapping.ClrType)
            {
                value = Expression.Convert(value, mapping.ClrType);
            }

            return value;
        }

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        internal object? ReadModel(
            DbDataReader reader,
            int ordinal,
            Type modelType,
            bool nullable
        )
        {
            var mappedType = Nullable.GetUnderlyingType(_mapping.ClrType) ?? _mapping.ClrType;

            if ((Nullable.GetUnderlyingType(modelType) ?? modelType) != mappedType)
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.QualificationUndetermined,
                    "The ordinary scalar shape differs from its actual model mapping type.");
            }

            var read = Volatile.Read(ref _readModel);

            if (read is null)
            {
                lock (_modelGate)
                {
                    read = _readModel;

                    if (read is null)
                    {
                        read = CompileModel();
                        Volatile.Write(ref _readModel, read);
                    }
                }
            }

            return read(
                reader,
                ordinal,
                nullable,
                !modelType.IsValueType || Nullable.GetUnderlyingType(modelType) is not null);
        }

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        private Func<DbDataReader, int, bool, bool, object?> CompileModel()
        {
            var reader = Expression.Parameter(typeof(DbDataReader), "reader");
            var ordinal = Expression.Parameter(typeof(int), "ordinal");
            var nullable = Expression.Parameter(typeof(bool), "nullable");
            var nullableModel = Expression.Parameter(typeof(bool), "nullableModel");
            var mappedType = Nullable.GetUnderlyingType(_mapping.ClrType) ?? _mapping.ClrType;
            Expression absent = Expression.Condition(
                nullableModel,
                Expression.Constant(null, typeof(object)),
                Expression.Convert(Expression.Default(mappedType), typeof(object)));

            if (_mapping.Converter is { ConvertsNulls: true } converter)
            {
                absent = Expression.Convert(
                    new Replace(
                            converter.ConvertFromProviderExpression.Parameters[0],
                            Expression.Default(converter.ProviderClrType))
                        .Visit(converter.ConvertFromProviderExpression.Body)!,
                    typeof(object));
            }

            var body = Expression.Condition(
                Expression.AndAlso(
                    nullable,
                    Expression.Call(reader, nameof(DbDataReader.IsDBNull), null, ordinal)),
                absent,
                Expression.Convert(Value(_mapping, reader, ordinal), typeof(object)));

            return Expression
                .Lambda<Func<DbDataReader, int, bool, bool, object?>>(
                    body,
                    reader,
                    ordinal,
                    nullable,
                    nullableModel)
                .Compile();
        }
    }

    private sealed class Replace : ExpressionVisitor
    {
        private readonly Expression _source;
        private readonly Expression _target;

        public Replace(
            Expression source,
            Expression target
        )
        {
            _source = source;
            _target = target;
        }

        public override Expression? Visit(
            Expression? node
        ) => ReferenceEquals(node, _source)
            ? _target
            : base.Visit(node);
    }
}
