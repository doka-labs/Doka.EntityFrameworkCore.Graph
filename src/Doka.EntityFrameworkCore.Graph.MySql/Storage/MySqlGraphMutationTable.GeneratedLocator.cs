namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphMutationTable
{
    // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core and
    // ADO.NET exchange them as object.
    /// <summary>Correlates one MySQL insertion using native identity and supplied physical key components.</summary>
    private string MySqlGeneratedLocatorSql(
        string insert,
        string selection,
        IReadOnlyList<IProperty> locator,
        IReadOnlyDictionary<IProperty, object?> values,
        List<MySqlGraphParameter> parameters
    )
    {
        var predicate = new string[locator.Count];
        var generated = 0;

        for (var index = 0; index < locator.Count; index++)
        {
            var property = locator[index];

            if (values.TryGetValue(property, out var supplied))
            {
                if (supplied is null)
                {
                    throw Invariant("A supplied generated-insertion locator component cannot be NULL.");
                }

                var name = "output" + index.ToString(CultureInfo.InvariantCulture);
                parameters.Add(new MySqlGraphParameter(name, property.GetRelationalTypeMapping(), supplied, false));
                predicate[index] = $$"""{{Column(property)}} = @{{name}}""";

                continue;
            }

            if (property.FindAnnotation("Doka:MySql:ValueGenerationStrategy")
                        ?.Value
                    is not MySqlValueGenerationStrategy.AutoIncrement
                || ++generated != 1)
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.UnsupportedCombination,
                    "MySQL output correlation requires supplied key components and one native AUTO_INCREMENT key.");
            }

            predicate[index] = $$"""{{Column(property)}} = LAST_INSERT_ID()""";
        }

        // WHY: LAST_INSERT_ID is connection-local and restores trigger-local changes. Both statements
        // execute in one protected native batch, so no Host callback can issue another insert between them.
        // A multirow INSERT cannot attribute every key from this value; this route inserts exactly one row.
        return $$"""
            {{insert}}; SELECT {{selection}} FROM {{Address}} WHERE {{string.Join(" AND ", predicate)}} AND
             ROW_COUNT() = 1
            """;
    }
}
