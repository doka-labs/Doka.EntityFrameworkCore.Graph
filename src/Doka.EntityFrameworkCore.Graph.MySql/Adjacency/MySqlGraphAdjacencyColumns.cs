namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Binds shared physical assignments to the native mapped table.</summary>
internal readonly struct MySqlGraphAdjacencyColumns : IGraphAdjacencyColumnValues
{
    private readonly MySqlGraphMutationTable _table;

    public MySqlGraphAdjacencyColumns(
        MySqlGraphMutationTable table
    )
    {
        _table = table;
    }

    public IProperty Property(
        string name
    ) => _table.Property(name);
}
