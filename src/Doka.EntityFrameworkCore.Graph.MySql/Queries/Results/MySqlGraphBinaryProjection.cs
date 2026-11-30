namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Preserves native binary identity and ordering while selecting its genuine byte transport.</summary>
internal static class MySqlGraphBinaryProjection
{
    private static readonly MethodInfo s_marker = typeof(MySqlGraphBinaryProjection).GetMethod(nameof(Value))!;
    private static readonly ConditionalWeakTable<RelationalTypeMapping, BinaryReadMapping> s_mappings = new();
    private static readonly ConditionalWeakTable<DbDataReader, HashSet<int>> s_layouts = new();

    /// <summary>Marks a qualified Graph scalar projection for native SQL translation.</summary>
    [UsedImplicitly]
    public static T Value<T>(
        T value
    ) => throw new InvalidOperationException(
        "A Graph binary projection must be translated by its native provider.");

    internal static Expression Wrap(
        Expression expression,
        RelationalTypeMapping mapping
    ) => IsCandidate(mapping)
        ? Expression.Call(s_marker.MakeGenericMethod(expression.Type), expression)
        : expression;

    private static RelationalTypeMapping Mapping(
        RelationalTypeMapping source
    ) => source is BinaryReadMapping || !IsCandidate(source)
        ? source
        : s_mappings.GetValue(source, static mapping => new BinaryReadMapping(mapping));

    /// <summary>Changes only the Graph materializer mapping; native operators and operands are preserved.</summary>
    internal static SqlExpression Remap(
        SqlExpression expression
    )
    {
        if (expression.TypeMapping is not { } original)
        {
            return expression;
        }

        var mapping = Mapping(original);

        if (ReferenceEquals(mapping, original))
        {
            return expression;
        }

        return expression switch
        {
            ColumnExpression column => column.ApplyTypeMapping(mapping),
            ScalarSubqueryExpression subquery => subquery.ApplyTypeMapping(mapping),
            SqlFunctionExpression function => function.ApplyTypeMapping(mapping),
            SqlConstantExpression constant => constant.ApplyTypeMapping(mapping),
            SqlParameterExpression parameter => parameter.ApplyTypeMapping(mapping),
            SqlUnaryExpression unary => new SqlUnaryExpression(unary.OperatorType, unary.Operand, unary.Type, mapping),
            SqlBinaryExpression binary => new SqlBinaryExpression(
                binary.OperatorType,
                binary.Left,
                binary.Right,
                binary.Type,
                mapping),
            CaseExpression conditional => new CaseExpression(
                conditional.Operand,
                conditional
                    .WhenClauses
                    .Select(clause => new CaseWhenClause(clause.Test, Remap(clause.Result)))
                    .ToArray(),
                conditional.ElseResult is null
                    ? null
                    : Remap(conditional.ElseResult)),
            CollateExpression collated => new CollateExpression(Remap(collated.Operand), collated.Collation),
            DistinctExpression distinct => new DistinctExpression(Remap(distinct.Operand)),
            _ => throw new GraphQueryException(
                GraphQueryFailureReason.QualificationUndetermined,
                "The Graph binary result projection has no qualified native scalar expression."),
        };
    }

    private static bool IsCandidate(
        RelationalTypeMapping mapping
    ) => (mapping.Converter?.ProviderClrType ?? mapping.ClrType) == typeof(byte[])
        && mapping.StoreTypeNameBase.ToLowerInvariant() is "binary" or "varbinary"
        && mapping.Size == 16;

    /// <summary>Reads original bytes, including values shorter than their declared VARBINARY length.</summary>
    [UsedImplicitly]
    public static byte[] Read(
        DbDataReader reader,
        int ordinal
    )
    {
        var qualified = s_layouts.GetOrCreateValue(reader);

        if (!qualified.Contains(ordinal))
        {
            var schema = reader.GetColumnSchema();

            if (schema.Count != reader.FieldCount
                || (uint)ordinal >= (uint)schema.Count
                || schema[ordinal].ColumnOrdinal != ordinal
                || schema[ordinal].ColumnSize != 16
                || schema[ordinal].DataType is not { } type
                || type != reader.GetFieldType(ordinal)
                || (type != typeof(byte[]) && type != typeof(Guid))
                || !StringComparer.Ordinal.Equals(schema[ordinal].ColumnName, reader.GetName(ordinal)))
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.QualificationUndetermined,
                    "The Graph binary projection has no exact native sixteen-byte result layout.");
            }

            qualified.Add(ordinal);
        }

        return MySqlGraphNativeBinaryCarrier.ReadProjection(reader, ordinal);
    }

    private sealed class BinaryReadMapping : RelationalTypeMapping
    {
        private static readonly MethodInfo s_readMethod = typeof(MySqlGraphBinaryProjection).GetMethod(nameof(Read))!;
        private readonly RelationalTypeMapping _source;

        internal BinaryReadMapping(
            RelationalTypeMapping source
        ) : this(
            source,
            new RelationalTypeMappingParameters(
                new CoreTypeMappingParameters(
                    source.ClrType,
                    source.Converter,
                    source.Comparer,
                    source.KeyComparer,
                    source.ProviderValueComparer,
                    valueGeneratorFactory: null,
                    source.ElementTypeMapping,
                    source.JsonValueReaderWriter),
                source.StoreType,
                source.StoreTypePostfix,
                source.DbType,
                source.IsUnicode,
                source.Size,
                source.IsFixedLength,
                source.Precision,
                source.Scale)) { }

        private BinaryReadMapping(
            RelationalTypeMapping source,
            RelationalTypeMappingParameters parameters
        )
            : base(parameters)
        {
            _source = source;
        }

        protected override RelationalTypeMapping Clone(
            RelationalTypeMappingParameters parameters
        ) => new BinaryReadMapping(_source, parameters);

        // WHY: A mapped column value carries the CLR type of its EF Core property; EF Core and ADO.NET exchange it as
        // object.
        public override DbParameter CreateParameter(
            DbCommand command,
            string name,
            object? value,
            bool? nullable = null,
            ParameterDirection direction = ParameterDirection.Input
        ) => _source.CreateParameter(command, name, value, nullable, direction);

        // WHY: A mapped column value carries the CLR type of its EF Core property; EF Core and ADO.NET exchange it as
        // object.
        public override string GenerateProviderValueSqlLiteral(
            object? value
        ) => _source.GenerateProviderValueSqlLiteral(value);

        public override Expression CustomizeDataReaderExpression(
            Expression expression
        )
        {
            if (expression is not MethodCallExpression { Object: { } reader, Arguments.Count: 1 } call)
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.QualificationUndetermined,
                    "The native binary materializer has no exact reader and ordinal expression.");
            }

            return Expression.Call(s_readMethod, Expression.Convert(reader, typeof(DbDataReader)), call.Arguments[0]);
        }
    }
}
