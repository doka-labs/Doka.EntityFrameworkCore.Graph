namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphSetPopulation
{
    /// <summary>Copies only the observed page; the subsequent activation still validates the complete target.</summary>
    internal static Task PopulatePageAsync(
        MySqlGraphWriteProtection.MaintenanceScope scope,
        GraphAdjacencySetPopulation plan,
        MySqlGraphWriteProtection.CurrentPage page,
        ulong generation,
        CancellationToken cancellationToken
    )
    {
        scope.RequireRebuildGeneration(generation);
        var protection = scope.Protection;
        var source = plan.OriginalSource;
        if (!ReferenceEquals(page.Source, source))
        {
            throw GraphRelationalAdjacencyState.Invalid("A population page belongs to a different source.");
        }

        return InsertPageAsync(protection, plan, generation, page.Count, Coordinate, cancellationToken);

        object? Coordinate(
            int index,
            IProperty property
        )
        {
            var row = page[index];
            page.RequireRow(scope, row);
            var key = source.Key
                ?? (ReferenceEquals(property, source.SourceKey!.Properties[0].Metadata)
                    ? source.SourceKey
                    : source.TargetKey!);

            return page
                .Root
                .Components(key, row)[0];
        }
    }

    /// <summary>Inserts and verifies the protected original coordinates for one authorized generation.</summary>
    internal static async Task InsertPageAsync(
        MySqlGraphWriteProtection protection,
        GraphAdjacencySetPopulation plan,
        ulong generation,
        int count,
        Func<int, IProperty, object?> coordinate,
        CancellationToken cancellationToken
    )
    {
        protection.GenerationState.RequireGeneration(generation);

        foreach (var role in plan.Roles)
        {
            var parameters = new List<MySqlGraphParameter>(Parameters(protection, role, generation));
            var selection = plan.PageSelection(
                count,
                (index, property) =>
                {
                    var name = "key" + parameters.Count.ToString(CultureInfo.InvariantCulture);
                    parameters.Add(
                        new MySqlGraphParameter(
                            name,
                            property.GetRelationalTypeMapping(),
                            coordinate(index, property),
                            false));

                    return "@" + name;
                });

            var insert = plan.InsertSql(role, "@population_scope", "@population_generation", selection);
            protection.BeforeEffect();
            _ = await MySqlGraphCommand
                .ExecuteAsync(
                    protection.Frame.Lease,
                    protection.Frame.Execution,
                    insert,
                    parameters,
                    cancellationToken)
                .ConfigureAwait(false);

            protection.Validate();
            var matches = plan.PageReadbackSql(role, "@population_scope", "@population_generation", selection);
            var expected = count.ToString(CultureInfo.InvariantCulture);
            var check = $"SELECT CASE WHEN COUNT(*) = {expected} THEN 1 ELSE 0 END FROM ({matches}) dg_matched";
            if (!await ScalarAsync(protection, check, parameters, cancellationToken)
                .ConfigureAwait(false))
            {
                throw GraphRelationalAdjacencyState.Invalid("The copied page lost a native adjacency witness.");
            }
        }
    }
}
