namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphWriteProtection
{
    internal static bool IsPlainHostSource(
        GraphSourceDescriptor source
    )
    {
        var metadata = source.Metadata;

        if (source.Roles.Any(role => role.Kind is GraphRoleKind.SourceFilter)
            || metadata.BaseType is not null || metadata.GetDerivedTypes().Any() || metadata.IsOwned()
            || metadata.GetDeclaredQueryFilters().Count != 0 || metadata.GetSqlQuery() is not null
            || metadata.GetViewName() is not null)
        {
            return false;
        }

        var tables = metadata.GetTableMappings().ToArray();

        return tables.Length == 1 && tables[0].Table.EntityTypeMappings.Count() == 1;
    }
}
