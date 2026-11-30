namespace Doka.EntityFrameworkCore.Graph;

// WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
// exchange them as object.
/// <summary>Preserves logical scalar input cells using the native shaper's actual projection bindings.</summary>
internal static class GraphRelationalInputProjection
{
    internal const string Tag = "doka-graph-native-input-projection-1";
    internal const string PublicationParameter = "__doka_graph_input_layout";

    /// <summary>Recognizes only the two existing scalar transport carriers, including nested tuple tails.</summary>
    internal static bool IsCarrier(
        Type type
    ) => type == typeof(object[]) || IsTuple(type);

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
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
            var scalar = Scalar(cells[index]);

            if (scalar is ProjectionBindingExpression binding
                && select.GetProjection(binding) is ConstantExpression { Value: int ordinal and >= 0 }
                && ordinal < originalProjectionCount)
            {
                ordinals[index] = ordinal;
            }
            else if (TryParameter(scalar, out var parameter))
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

                ordinals[index] = select.AddToProjection(value);
            }
            else if (scalar is ConstantExpression constant)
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

                ordinals[index] = select.AddToProjection(value);
            }
            else
            {
                // WHY: Arbitrary client calculations have no native scalar transport contract.
                // A shaper ordinal is authoritative; counting SQL columns or guessing an expression is not.
                throw Unsupported();
            }
        }

        select = NamePhysicalCells(select);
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

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private static void Collect(
        Expression carrier,
        List<Expression> cells,
        QueryCompilationContext compilation
    )
    {
        // WHY: Tuple Rest chains can be arbitrarily deep; consume each tail without growing the call stack.
        while (true)
        {
            if (IsTuple(carrier.Type)
                && TryParameter(carrier, out var parameter))
            {
                var values = Expression.Property(
                    QueryCompilationContext.QueryContextParameter,
                    nameof(QueryContext.Parameters));

                var supplied = Expression.Convert(
                    Expression.Property(
                        values,
                        "Item",
                        Expression.Constant(parameter.Name)),
                    carrier.Type);

                CollectParameterTuple(supplied, cells, compilation);

                return;
            }

            // WHY: A provider can fold an entirely constant tuple or tuple tail in the final shaper.
            // The standard ValueTuple field order retains its exact scalar cells without running client code.
            if (carrier is ConstantExpression { Value: ITuple tuple }
                && IsTuple(carrier.Type))
            {
                List<Type> types = [];
                CollectTypes(carrier.Type, types);

                if (tuple.Length != types.Count)
                {
                    throw Unsupported();
                }

                // WHY: Pair each flattened tuple value with its declared scalar type at the same ordinal.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var index = 0; index < types.Count; index++)
                {
                    var value = tuple[index];
                    var scalar = Expression.Constant(value, value?.GetType() ?? types[index]);
                    cells.Add(
                        scalar.Type == types[index]
                            ? scalar
                            : Expression.Convert(scalar, types[index]));
                }

                return;
            }

            if (carrier is NewArrayExpression { NodeType: ExpressionType.NewArrayInit } array
                && array.Type == typeof(object[]))
            {
                // WHY: Append indexed array-expression cells in their declared projection order.
                // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
                for (var index = 0; index < array.Expressions.Count; index++)
                {
                    cells.Add(array.Expressions[index]);
                }

                return;
            }

            if (carrier is not NewExpression created
                || !IsTuple(created.Type))
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.UnsupportedCombination,
                    "Native scalar input has an unsupported carrier node "
                    + carrier.NodeType
                    + " of type "
                    + carrier.Type.FullName
                    + ".");
            }

            var count = Math.Min(7, created.Arguments.Count);

            // WHY: Append head arguments before following Rest, preserving their indexed constructor order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < count; index++)
            {
                cells.Add(created.Arguments[index]);
            }

            if (created.Arguments.Count == 8)
            {
                carrier = created.Arguments[7];

                continue;
            }

            return;
        }
    }

    private static bool TryParameter(
        Expression expression,
        [NotNullWhen(true)] out QueryParameterExpression? parameter
    )
    {
        if (expression is QueryParameterExpression supplied)
        {
            parameter = supplied;

            return true;
        }

        if (expression is MethodCallExpression
            {
                Object: null,
                Method: { Name: "GetParameterValue", DeclaringType: { } owner },
                Arguments.Count: 2,
            } call
            && owner.Assembly == typeof(SelectExpression).Assembly
            && owner.FullName
            == "Microsoft.EntityFrameworkCore.Query.Internal.RelationalProjectionBindingExpressionVisitor"
            && ReferenceEquals(call.Arguments[0], QueryCompilationContext.QueryContextParameter)
            && call.Arguments[1] is ConstantExpression { Value: string name }
            && call.Method.IsGenericMethod
            && call.Method.GetGenericArguments()
                .Length
            == 1)
        {
            // WHY: EF's final client shaper reads a query parameter through this exact native
            // getter. Read its public parameter map directly; never invoke arbitrary shaper calls.
            parameter = new QueryParameterExpression(name, expression.Type);

            return true;
        }

        parameter = null;

        return false;
    }

    private static void CollectParameterTuple(
        Expression tuple,
        List<Expression> cells,
        QueryCompilationContext compilation
    )
    {
        // WHY: Register scalar cells in head-to-tail order without a recursive call for every Rest field.
        while (true)
        {
            var arguments = tuple.Type.GenericTypeArguments;
            var count = Math.Min(7, arguments.Length);

            // WHY: Item field names and registered parameter ordinals depend on the same ordered head index.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < count; index++)
            {
                var field = Expression.Field(tuple, "Item" + (index + 1).ToString(CultureInfo.InvariantCulture));
                var name = "__doka_graph_input_cell_" + cells.Count.ToString(CultureInfo.InvariantCulture);
                cells.Add(
                    compilation.RegisterRuntimeParameter(
                        name,
                        Expression.Lambda(field, QueryCompilationContext.QueryContextParameter)));
            }

            if (arguments.Length != 8)
            {
                return;
            }

            tuple = Expression.Field(tuple, "Rest");
        }
    }

    private static void CollectTypes(
        Type tuple,
        List<Type> types
    )
    {
        // WHY: Follow the tuple's single Rest type directly, retaining field order with constant call-stack usage.
        while (true)
        {
            var arguments = tuple.GenericTypeArguments;
            var count = Math.Min(7, arguments.Length);

            // WHY: Append only the seven scalar head types before following the eighth Rest type.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < count; index++)
            {
                types.Add(arguments[index]);
            }

            if (arguments.Length != 8)
            {
                return;
            }

            tuple = arguments[7];
        }
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private static Expression Scalar(
        Expression expression
    )
    {
        while (expression is UnaryExpression
            {
                NodeType: ExpressionType.Convert or ExpressionType.ConvertChecked,
                Method: null,
            } conversion
            && (conversion.Type == typeof(object)
                || Nullable.GetUnderlyingType(conversion.Type) == conversion.Operand.Type
                || Nullable.GetUnderlyingType(conversion.Operand.Type) == conversion.Type))
        {
            expression = conversion.Operand;
        }

        return expression;
    }

    private static GraphQueryException Unsupported() => new(
        GraphQueryFailureReason.UnsupportedCombination,
        "Native projected input requires a complete scalar shaper with qualified SQL bindings.");
}
