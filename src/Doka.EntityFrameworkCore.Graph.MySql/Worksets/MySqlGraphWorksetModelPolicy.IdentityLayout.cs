namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphWorksetModelPolicy
{
    private static GraphWorksetIdentityLayout RequireInstalledIdentityLayout(
        MySqlGraphSession session
    )
    {
        var descriptor = session.Descriptor.Workset;
        var mappings = session.Context.GetService<IRelationalTypeMappingSource>();
        var query = descriptor.Model.FindEntityType(descriptor.NodeEntityName)!;
        var layout = ModelIdentityLayout(query, mappings);
        var scope = GraphWorksetModelLayout.ScopeColumns(query, layout);
        var owner = descriptor.Model.FindEntityType(descriptor.OwnerEntityName)!;
        Require(owner, scope);

        foreach (var name in new[]
            {
                descriptor.VisitedEntityName, descriptor.CurrentEntityName, descriptor.NextEntityName,
            })
        {
            var row = descriptor.Model.FindEntityType(name)!;
            var identity = GraphWorksetModelLayout.RowIdentityColumns(query, layout);
            Require(row, identity);
        }

        foreach (var row in descriptor.InstalledResultEntities)
        {
            Require(
                row,
                scope
                    .Append("Sequence")
                    .ToArray());
        }

        return layout;

        static void Require(
            IReadOnlyEntityType row,
            IReadOnlyList<string> expected
        )
        {
            if (row
                    .GetKeys()
                    .Count()
                != 1
                || row.FindPrimaryKey() is not { } key
                || !key
                    .Properties
                    .Select(property => property.Name)
                    .SequenceEqual(expected))
            {
                throw Unsupported("Installed workset metadata differs from its qualified complete identity layout.");
            }
        }
    }

    private static GraphWorksetIdentityLayout ModelIdentityLayout(
        IReadOnlyEntityType row,
        IRelationalTypeMappingSource mappings
    ) => GraphWorksetModelLayout.Qualify(
        row,
        properties => MySqlGraphResultLookupLayout.ModelEligible(properties, mappings));
}
