namespace Doka.EntityFrameworkCore.Graph;

// WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
// exchange them as object.
/// <summary>Preserves logical scalar input cells using the native shaper's actual projection bindings.</summary>
internal static partial class GraphRelationalInputProjection
{
    internal const string Tag = "doka-graph-native-input-projection-1";
    internal const string PublicationParameter = "__doka_graph_input_layout";

    /// <summary>Recognizes only the two existing scalar transport carriers, including nested tuple tails.</summary>
    internal static bool IsCarrier(
        Type type
    ) => type == typeof(object[]) || IsTuple(type);

    /// <summary>Preserves actual native SQL ordinals and publishes their logical consumers per execution.</summary>
    internal static Expression Apply(
        Expression translated,
        IServiceProvider services,
        QueryCompilationContext compilation
    )
    {
        if (translated is not ShapedQueryExpression { QueryExpression: SelectExpression select } shaped
            || !IsCarrier(shaped.ShaperExpression.Type))
        {
            throw Unsupported();
        }

        List<Expression> cells = [];
        Collect(shaped.ShaperExpression, cells, compilation);
        var originalProjectionCount = select.Projection.Count;
        var ordinals = new int[cells.Count];

        for (var index = 0; index < ordinals.Length; index++)
        {
            ordinals[index] = Ordinal(Scalar(cells[index]), select, originalProjectionCount, services);
        }

        select = NamePhysicalCells(select);
        var layout = CreateLayout(select, ordinals);

        compilation.RegisterRuntimeParameter(
            PublicationParameter,
            Expression.Lambda(
                Expression.Call(
                    typeof(GraphRelationalInputProjectionCapture),
                    nameof(GraphRelationalInputProjectionCapture.Publish),
                    Type.EmptyTypes,
                    QueryCompilationContext.QueryContextParameter,
                    Expression.Constant(layout)),
                QueryCompilationContext.QueryContextParameter));

        // WHY: Repeating a native expression can draw another random value or run another volatile
        // function. Preserve the original physical SQL projections, then repeat their stored values.
        // Runtime parameters execute on cache hits too; the immutable layout captures no Host or request.
        return shaped.UpdateQueryExpression(select);
    }

    // WHY: Constant cells carry the CLR types of their EF Core properties; EF Core and ADO.NET exchange them as
    // object.
    private static int Ordinal(
        Expression scalar,
        SelectExpression select,
        int originalProjectionCount,
        IServiceProvider services
    )
    {
        if (scalar is ProjectionBindingExpression binding
            && select.GetProjection(binding) is ConstantExpression { Value: int ordinal and >= 0 }
            && ordinal < originalProjectionCount)
        {
            return ordinal;
        }

        if (TryParameter(scalar, out var parameter))
        {
            var mapping = services
                    .GetRequiredService<IRelationalTypeMappingSource>()
                    .FindMapping(parameter.Type)
                ?? throw Unsupported();

            var value = new SqlParameterExpression(
                parameter.Name,
                parameter.Name,
                parameter.Type,
                !parameter.Type.IsValueType || Nullable.GetUnderlyingType(parameter.Type) is not null,
                ParameterTranslationMode.Parameter,
                mapping);

            return select.AddToProjection(value);
        }

        if (scalar is ConstantExpression constant)
        {
            var type = constant.Type == typeof(object)
                ? constant.Value?.GetType() ?? typeof(string)
                : constant.Type;

            var mapping = services
                    .GetRequiredService<IRelationalTypeMappingSource>()
                    .FindMapping(type)
                ?? throw Unsupported();

            var value = services
                .GetRequiredService<ISqlExpressionFactory>()
                .Constant(constant.Value, type, mapping);

            return select.AddToProjection(value);
        }

        // WHY: Arbitrary client calculations have no native scalar transport contract.
        // A shaper ordinal is authoritative; counting SQL columns or guessing an expression is not.
        throw Unsupported();
    }

    private static GraphRelationalInputProjectionLayout CreateLayout(
        SelectExpression select,
        int[] ordinals
    )
    {
        var types = new string[select.Projection.Count];

        for (var index = 0; index < types.Length; index++)
        {
            types[index] = select.Projection[index].Expression.TypeMapping?.StoreType ?? throw Unsupported();
        }

        var evaluation = GraphResultBasisRepeatability.Inspect(select);
        var layout = new GraphRelationalInputProjectionLayout(ordinals, types)
        {
            TotalNativeProjection = GraphResultBasisRepeatability.TotalEvaluation(select),
            StableNativeValues = evaluation.StableValues,
            RepeatableNativeEvaluation = evaluation.RepeatableSelection,
            PhysicalAliases = select
                .Projection
                .Select(projection => projection.Alias)

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray(),
            Mappings = select
                .Projection
                .Select(projection => projection.Expression.TypeMapping
                    ?? throw Unsupported())

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray(),
        };

        return layout;
    }

    private static SelectExpression NamePhysicalCells(
        SelectExpression select
    )
    {
        var missing = false;

        // WHY: Scan indexed projection aliases and stop as soon as an unnamed native column is found.
        // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
        for (var index = 0; index < select.Projection.Count; index++)
        {
            if (string.IsNullOrEmpty(select.Projection[index].Alias))
            {
                missing = true;

                break;
            }
        }

        if (!missing)
        {
            return select;
        }

        var aliases = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // WHY: Collect existing aliases from the indexed projection before assigning any missing names.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < select.Projection.Count; index++)
        {
            if (!string.IsNullOrEmpty(select.Projection[index].Alias))
            {
                aliases.Add(select.Projection[index].Alias);
            }
        }

        ProjectionExpression[]? updated = null;

        for (var index = 0; index < select.Projection.Count; index++)
        {
            var projection = select.Projection[index];

            if (!string.IsNullOrEmpty(projection.Alias))
            {
                continue;
            }

            // WHY: A top-level CASE/constant can have no SQL alias. Native derived copies need
            // an explicit address; naming the actual projection preserves its ordinal and mapping.
            var prefix = "dg_cell_" + index.ToString(CultureInfo.InvariantCulture);
            var alias = prefix;
            var suffix = 0;

            while (!aliases.Add(alias))
            {
                alias = prefix + "_" + (++suffix).ToString(CultureInfo.InvariantCulture);
            }

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            updated ??= select.Projection.ToArray();
            updated[index] = new ProjectionExpression(projection.Expression, alias);
        }

        return updated is null
            ? select
            : select.Update(
                select.Tables,
                select.Predicate,
                select.GroupBy,
                select.Having,
                updated,
                select.Orderings,
                select.Offset,
                select.Limit);
    }

    private static bool IsTuple(
        Type type
    )
    {
        if (!type.IsGenericType)
        {
            return false;
        }

        var definition = type.GetGenericTypeDefinition();

        return definition == typeof(ValueTuple<>)
            || definition == typeof(ValueTuple<,>)
            || definition == typeof(ValueTuple<,,>)
            || definition == typeof(ValueTuple<,,,>)
            || definition == typeof(ValueTuple<,,,,>)
            || definition == typeof(ValueTuple<,,,,,>)
            || definition == typeof(ValueTuple<,,,,,,>)
            || definition == typeof(ValueTuple<,,,,,,,>);
    }
}
