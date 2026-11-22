namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Translates closed scalar page comparisons using each actual native column mapping.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class GraphRelationalPagingComparisonPlugin : IMethodCallTranslatorPlugin
{
    internal const string OffsetFunction = "__doka_graph_long_offset_1";

    public GraphRelationalPagingComparisonPlugin(
        ISqlExpressionFactory sql
    )
    {
        Translators = [new Translator(sql)];
    }

    public IEnumerable<IMethodCallTranslator> Translators { get; }

    private sealed class Translator : IMethodCallTranslator
    {
        private readonly ISqlExpressionFactory _sql;

        internal Translator(
            ISqlExpressionFactory sql
        )
        {
            _sql = sql;
        }

        public SqlExpression? Translate(
            SqlExpression? instance,
            MethodInfo method,
            IReadOnlyList<SqlExpression> arguments,
            IDiagnosticsLogger<DbLoggerCategory.Query> logger
        )
        {
            if (method.DeclaringType == typeof(GraphPagingQuery)
                && method.Name == nameof(GraphPagingQuery.NativeOffset)
                && arguments.Count == 1)
            {
                return _sql.Function(OffsetFunction, arguments, false, [false], typeof(int));
            }

            if (method.DeclaringType != typeof(GraphPagingQuery)
                || method.Name is not ("NativeGreaterThan" or "NativeLessThan")
                || arguments.Count != 2)
            {
                return null;
            }

            var left = arguments[0];
            var right = _sql.ApplyTypeMapping(arguments[1], left.TypeMapping);

            return method.Name == "NativeGreaterThan"
                ? _sql.GreaterThan(left, right)
                : _sql.LessThan(left, right);
        }
    }
}
