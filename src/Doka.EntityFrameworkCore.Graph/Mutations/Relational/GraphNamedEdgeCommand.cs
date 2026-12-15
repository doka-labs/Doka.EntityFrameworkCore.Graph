namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Pairs provider-delimited SQL with each integer coordinate's mapped parameter.</summary>
internal sealed class GraphNamedEdgeCommand
{
    private readonly ISqlGenerationHelper _sql;

    internal GraphNamedEdgeCommand(
        ISqlGenerationHelper sql
    )
    {
        _sql = sql;
    }

    internal string Text { get; set; } = string.Empty;

    // WHY: Parameters can carry different CLR integer widths within the same row.
    internal List<(string Name, IProperty Property, object Value)> Parameters { get; } = [];

    internal string Bind<T>(
        IProperty property,
        T value
    )
        where T : notnull
    {
        var name = "dg_edge_" + Parameters.Count.ToString(CultureInfo.InvariantCulture);
        Parameters.Add((name, property, value));

        return _sql.GenerateParameterName(name);
    }
}
