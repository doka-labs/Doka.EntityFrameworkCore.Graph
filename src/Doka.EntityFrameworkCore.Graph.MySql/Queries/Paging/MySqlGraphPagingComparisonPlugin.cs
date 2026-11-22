namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Translates closed scalar page comparisons using each actual native column mapping.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class MySqlGraphPagingComparisonPlugin : IMethodCallTranslatorPlugin
{
    internal const string OffsetFunction = "__doka_graph_long_offset_1";

    /// <summary>Creates the native scalar-comparison translators.</summary>
    public MySqlGraphPagingComparisonPlugin()
    {
        Translators = [new Translator()];
    }

    /// <inheritdoc />
    public IEnumerable<IMethodCallTranslator> Translators { get; }

    private sealed class Translator : IMethodCallTranslator
    {
        /// <inheritdoc />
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
