namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Translates closed scalar page comparisons using each actual native column mapping.</summary>
internal sealed class MySqlGraphPagingComparisonPlugin : IMethodCallTranslatorPlugin
{
    internal const string OffsetFunction = "__doka_graph_long_offset_1";

    public MySqlGraphPagingComparisonPlugin(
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
            if (method.DeclaringType == typeof(MySqlGraphBinaryProjection)
                && method.Name == nameof(MySqlGraphBinaryProjection.Value)
                && arguments.Count == 1)
            {
                return MySqlGraphBinaryProjection.Remap(arguments[0]);
            }

            return null;
        }
    }
}
