namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Reads typed native scalar outputs through their actual EF mapping and converter.</summary>
internal static class GraphRelationalMappedReader
{
    private static readonly ConditionalWeakTable<RelationalTypeMapping, Reader> s_readers = new();

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    /// <summary>Preserves native typed getters and mapping customization before taking a detached model
    /// snapshot.</summary>
    internal static object? ReadValue(
        DbDataReader reader,
        int ordinal,
        IProperty property
    )
    {
        var mapping = property.GetRelationalTypeMapping();
        var value = s_readers
            .GetValue(mapping, static selected => new Reader(selected))
            .Read(reader, ordinal);

        if (value is not null
            && !(Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType).IsInstanceOfType(value))
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.QualificationUndetermined,
                "A native scalar output differs from its selected model mapping.");
        }

        return GraphHostProofValueSnapshots.Snapshot(property, value);
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    /// <summary>Reads a selected staging cell through its exact mapping without requiring a Host entity
    /// property.</summary>
    internal static object? ReadValue(
        DbDataReader reader,
        int ordinal,
        RelationalTypeMapping mapping
    )
    {
        var value = s_readers
            .GetValue(mapping, static selected => new Reader(selected))
            .Read(reader, ordinal);

        if (value is not null
            && !(Nullable.GetUnderlyingType(mapping.ClrType) ?? mapping.ClrType).IsInstanceOfType(value))
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.QualificationUndetermined,
                "A native staging cell differs from its selected model mapping.");
        }

        return GraphHostProofValueSnapshots.Snapshot(mapping.Comparer, value);
    }

    private sealed class Reader
    {
        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        internal Reader(
            RelationalTypeMapping mapping
        )
        {
            var reader = Expression.Parameter(typeof(DbDataReader), "reader");
            var ordinal = Expression.Parameter(typeof(int), "ordinal");
            var method = mapping.GetDataReaderMethod();
            var native = method.DeclaringType == typeof(DbDataReader)
                ? (Expression)reader
                : Expression.Convert(reader, method.DeclaringType!);

            var value = mapping.CustomizeDataReaderExpression(Expression.Call(native, method, ordinal));
            Expression absent = Expression.Constant(null, typeof(object));

            if (mapping.Converter is { } converter)
            {
                value = GraphRelationalProjection.Replace(
                    converter.ConvertFromProviderExpression.Body,
                    converter.ConvertFromProviderExpression.Parameters[0],
                    Expression.Convert(value, converter.ProviderClrType));

                if (converter.ConvertsNulls)
                {
                    // WHY: A null-converting Host codec owns this meaning as it does in EF materialization.
                    // DBNull remains absent only when that actual converter leaves it absent.
                    absent = Expression.Convert(
                        Expression.Invoke(
                            GraphRelationalProjection.Parameter(
                                converter.ConvertFromProvider,
                                typeof(Func<object?, object?>)),
                            Expression.Constant(null)),
                        typeof(object));
                }
            }
            else if (value.Type != mapping.ClrType)
            {
                value = Expression.Convert(value, mapping.ClrType);
            }

            var body = Expression.Condition(
                Expression.Call(reader, nameof(DbDataReader.IsDBNull), null, ordinal),
                absent,
                Expression.Convert(value, typeof(object)));

            Read = Expression
                .Lambda<Func<DbDataReader, int, object?>>(body, reader, ordinal)
                .Compile();
        }

        // WHY: A mapped column value carries the CLR type of its EF Core property; EF Core and ADO.NET exchange it as
        // object.
        internal Func<DbDataReader, int, object?> Read { get; }
    }
}
