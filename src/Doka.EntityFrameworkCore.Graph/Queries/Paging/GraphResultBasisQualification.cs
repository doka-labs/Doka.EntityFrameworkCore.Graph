namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Qualifies copied value domains without adding assumptions to output-expression contracts.</summary>
internal static class GraphResultBasisQualification
{
    internal static bool Inspect(
        GraphRelationalInputProjectionLayout layout,
        IReadOnlyList<GraphQueryOrder> order,
        bool numericOrderOnly,
        bool copyDirect
    )
    {
        if (!layout.TotalNativeProjection
            || !layout.StableNativeValues
            || order.Any(term => term.PositionConverter is not null)
            || layout.Mappings.Length != layout.StoreTypes.Length
            || layout.PhysicalAliases.Length != layout.StoreTypes.Length
            || layout.PhysicalAliases.Any(string.IsNullOrEmpty)
            || layout
                .PhysicalAliases
                .Distinct(StringComparer.Ordinal)
                .Count()
            != layout.StoreTypes.Length)
        {
            return false;
        }

        // WHY: Reject the first mapping whose converter or snapshot would transform copied native values.
        // ReSharper disable once LoopCanBeConvertedToQuery
        foreach (var mapping in layout.Mappings)
        {
            // WHY: No caller-supplied converter or snapshot is assumed idempotent or reversible.
            // A transformed provider value must not pass FromProvider/ToProvider again during copying.
            if (mapping.Converter is not null
                || !IdentitySnapshot(mapping))
            {
                return false;
            }
        }

        if (!copyDirect
            && (!layout.RepeatableNativeEvaluation
                || layout.Mappings.Any(mapping =>
                    !PlainSnapshotDomain(mapping))))
        {
            return false;
        }

        if (numericOrderOnly)
        {
            for (var index = 0; index < order.Count; index++)
            {
                var mapping = layout.Mappings[layout.Ordinals[index + 1]];
                var provider = mapping.Converter?.ProviderClrType ?? mapping.ClrType;
                var affinity = GraphQueryPageBasisSchema.SqliteAffinity(mapping.StoreTypeNameBase);

                if (!Numeric(provider)
                    || affinity is not ("INTEGER" or "REAL"))
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>Proves every buffered native cell fits the untransformed CLR transport domain.</summary>
    internal static bool TransportDomains(
        GraphRelationalInputProjectionLayout layout,
        IReadOnlyList<DbColumn> source
    )
    {
        if (source.Count != layout.Mappings.Length)
        {
            return false;
        }

        for (var index = 0; index < source.Count; index++)
        {
            var type = Nullable.GetUnderlyingType(layout.Mappings[index].ClrType)
                ?? layout.Mappings[index].ClrType;

            // WHY: Copying a complete Host result must not materialize an off-page value that
            // the reference never reads. DECIMAL wider than 28 digits has no full CLR decimal proof.
            if (source[index].DataType != type
                || (type == typeof(decimal)
                    && source[index].NumericPrecision is not (>= 1 and <= 28)))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IdentitySnapshot(
        RelationalTypeMapping mapping
    )
    {
        var expression = mapping.Comparer.SnapshotExpression;

        return ReferenceEquals(expression.Body, expression.Parameters[0]);
    }

    private static bool PlainSnapshotDomain(
        RelationalTypeMapping mapping
    )
    {
        var type = Nullable.GetUnderlyingType(mapping.ClrType) ?? mapping.ClrType;

        if (!(Numeric(type) && type != typeof(float) && type != typeof(double))
            && type != typeof(string)
            && type != typeof(decimal)
            && type != typeof(Guid))
        {
            return false;
        }

        // WHY: A custom reader transformation would run again when the final basis is read.
        // Qualification accepts only the ordinary native scalar getter, with no customization.
        var reader = Expression.Parameter(typeof(DbDataReader), "reader");
        var method = mapping.GetDataReaderMethod();

        if (method.DeclaringType != typeof(DbDataReader))
        {
            return false;
        }

        var getter = Expression.Call(reader, method, Expression.Constant(0));

        return ReferenceEquals(mapping.CustomizeDataReaderExpression(getter), getter);
    }

    private static bool Numeric(
        Type type
    )
    {
        type = Nullable.GetUnderlyingType(type) ?? type;

        return type == typeof(byte)
            || type == typeof(sbyte)
            || type == typeof(short)
            || type == typeof(ushort)
            || type == typeof(int)
            || type == typeof(uint)
            || type == typeof(long)
            || type == typeof(ulong)
            || type == typeof(float)
            || type == typeof(double);
    }
}
